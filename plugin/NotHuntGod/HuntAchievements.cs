using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dalamud.Plugin.Services;
using GameAchievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace NotHuntGod;

public sealed class HuntAchievement
{
    [JsonPropertyName("id")] public uint Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("points")] public int Points { get; set; }
    [JsonPropertyName("order")] public int Order { get; set; }
    [JsonPropertyName("type")] public int Type { get; set; }
}

/// <summary>Last-known achievement state, kept across a plugin reload / zone transition.</summary>
public sealed class HuntAchievementCacheEntry
{
    public uint Id { get; set; }
    public uint Current { get; set; }
    public uint Max { get; set; }
    public bool Completed { get; set; }
}

/// <summary>
/// Reads the local Hunt-achievement catalog (67 rows from the "怪物狩猎" achievement category) and
/// observes completion/progress through the game's own achievement state. Progress requests are
/// read-only server queries sent one at a time; no data is uploaded by this plugin.
/// </summary>
public sealed class HuntAchievementService
{
    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly List<HuntAchievement> all = [];
    private readonly Dictionary<uint, bool> completed = new();
    private readonly Dictionary<uint, (uint Current, uint Max)> progress = new();
    private readonly HashSet<uint> attempted = new();
    private uint? pendingId;
    private DateTime pendingSince = DateTime.MinValue;
    private DateTime nextRequestAt = DateTime.MinValue;
    private DateTime nextListRequestAt = DateTime.MinValue;
    private bool playerWasAvailable;
    private bool errorLogged;
    private bool killRefreshQueued;
    private DateTime killRefreshAt = DateTime.MinValue;
    private bool attemptedHadTimeout;
    private bool cacheDirty;
    private DateTime nextCacheSaveAt = DateTime.MinValue;

    public HuntAchievementService(string dataPath, Configuration config, IPluginLog log)
    {
        this.config = config;
        this.log = log;
        this.config.FavoriteAchievements ??= [];
        this.config.HuntAchievementCache ??= [];
        try
        {
            var json = File.ReadAllText(dataPath, System.Text.Encoding.UTF8);
            var items = JsonSerializer.Deserialize<List<HuntAchievement>>(json) ?? [];
            this.all = items.Where(a => a.Id > 0 && !string.IsNullOrWhiteSpace(a.Name))
                .OrderBy(a => a.Order).ThenBy(a => a.Id).ToList();
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 读取本地成就目录失败：{Path}", dataPath);
        }

        // Show last-known numbers immediately after a reload or zoning while the game
        // answers the fresh progress queries. The next successful reads overwrite them.
        foreach (var entry in this.config.HuntAchievementCache)
        {
            if (entry.Id == 0 || !this.all.Any(a => a.Id == entry.Id)) continue;
            if (entry.Completed) this.completed[entry.Id] = true;
            if (entry.Max > 0) this.progress[entry.Id] = (entry.Current, entry.Max);
        }
    }

    public IReadOnlyList<HuntAchievement> All => this.all;

    public bool CompletionLoaded { get; private set; }

    public uint? PendingId => this.pendingId;

    public string LastKillNote { get; private set; } = string.Empty;

    public DateTime? LastKillAt { get; private set; }

    public int AttemptedCount => this.attempted.Count;

    public int CompletedCount => this.all.Count(a => this.IsCompleted(a.Id));

    public int TotalPoints => this.all.Sum(a => a.Points);

    public int EarnedPoints => this.all.Where(a => this.IsCompleted(a.Id)).Sum(a => a.Points);

    public IEnumerable<HuntAchievement> Favorites => this.all.Where(a => this.IsFavorite(a.Id)).OrderBy(a => a.Order).ThenBy(a => a.Id);

    public bool IsFavorite(uint id) => this.config.FavoriteAchievements.Contains(id);

    public void ToggleFavorite(uint id)
    {
        if (!this.config.FavoriteAchievements.Remove(id))
            this.config.FavoriteAchievements.Add(id);
        this.config.Save();
    }

    public bool IsCompleted(uint id) => this.completed.TryGetValue(id, out var value) && value;

    public bool TryGetProgress(uint id, out uint current, out uint max)
    {
        if (this.progress.TryGetValue(id, out var value))
        {
            current = value.Current;
            max = value.Max;
            return true;
        }
        current = 0;
        max = 0;
        return false;
    }

    public bool WasAttempted(uint id) => this.attempted.Contains(id);

    public string ProgressLabel(HuntAchievement a)
    {
        if (this.IsCompleted(a.Id)) return "100%";
        if (this.TryGetProgress(a.Id, out var current, out var max) && max > 0)
            return $"{current}/{max} · {Math.Clamp(current * 100.0 / max, 0, 100):0}%";
        return this.WasAttempted(a.Id) ? "—" : "待读取";
    }

    public string CompactLabel(HuntAchievement a)
    {
        if (this.IsCompleted(a.Id)) return $"{a.Name} 已完成";
        if (this.TryGetProgress(a.Id, out var current, out var max) && max > 0)
            return $"{a.Name} {current}/{max}";
        return this.WasAttempted(a.Id) ? $"{a.Name} 未完成" : $"{a.Name} 读取中";
    }

    public void RequestProgressRefresh()
    {
        this.attempted.Clear();
        this.attemptedHadTimeout = false;
        this.pendingId = null;
        this.nextRequestAt = DateTime.UtcNow;
        this.killRefreshQueued = false;
    }

    /// <summary>
    /// Called when the shared platform history reports a killed SS / S / SSMinion / A / B
    /// in the player's current world. Completion is re-read automatically every update;
    /// a short debounce later we re-request per-achievement progress.
    /// </summary>
    public void NotifyHuntKills(IReadOnlyList<LiveSighting> kills)
    {
        if (kills.Count == 0) return;
        var latest = kills.OrderByDescending(k => k.LastUpdatedMs).First();
        this.LastKillNote = $"{HuntController.RankLabel(latest.Rank)} {latest.Name} · {latest.World?.Name ?? latest.WorldName}";
        this.LastKillAt = DateTime.UtcNow;
        this.killRefreshQueued = true;
        this.killRefreshAt = DateTime.UtcNow.AddSeconds(1);
        this.log.Information("[我不是猎神] 检测到本地击杀 {Rank} {Name} · {World}，刷新狩猎成就进度",
            HuntController.RankLabel(latest.Rank), latest.Name, latest.World?.Name ?? latest.WorldName);
    }

    /// <summary>
    /// A locally relevant sighting disappeared from a fresh snapshot before the 15-second
    /// history poll noticed the kill. Refresh progress right away; history remains the
    /// authoritative killed record used for the visible "最近击杀" note.
    /// </summary>
    public void NotifyLocalSightingRemoved()
    {
        this.killRefreshQueued = true;
        this.killRefreshAt = DateTime.UtcNow.AddSeconds(1);
        this.log.Debug("[我不是猎神] 当前地图有存活目击从快照消失，提前刷新狩猎成就进度");
    }

    /// <summary>Call from the framework thread. Safe before login / in the out-of-game harness.</summary>
    public unsafe void Update()
    {
        if (!Plugin.PlayerState.IsLoaded)
        {
            if (this.playerWasAvailable)
            {
                this.playerWasAvailable = false;
                this.ResetRuntime();
            }
            return;
        }

        if (!this.playerWasAvailable)
        {
            this.playerWasAvailable = true;
            this.ResetRuntime();
        }

        try
        {
            var ptr = GameAchievement.Instance();
            if (ptr == null) return;

            if (!Plugin.UnlockState.IsAchievementListLoaded)
            {
                this.CompletionLoaded = false;
                if (DateTime.UtcNow >= this.nextListRequestAt)
                {
                    this.nextListRequestAt = DateTime.UtcNow.AddSeconds(5);
                    ptr->RequestCompletedAchievements();
                }
                return;
            }

            var bits = ptr->CompletedAchievementsBitArray;
            var completionChanged = false;
            foreach (var a in this.all)
            {
                var nowCompleted = bits[(int)a.Id];
                if (!this.completed.TryGetValue(a.Id, out var oldCompleted) || oldCompleted != nowCompleted)
                {
                    this.completed[a.Id] = nowCompleted;
                    completionChanged = true;
                }
            }
            if (completionChanged) this.cacheDirty = true;
            if (!this.CompletionLoaded)
                this.log.Information("[我不是猎神] 成就列表已加载，开始核对成就进度（显示缓存 {Count} 项）", this.progress.Count);
            this.CompletionLoaded = true;

            var now = DateTime.UtcNow;
            if (this.killRefreshQueued && this.pendingId is null && now >= this.killRefreshAt)
            {
                this.killRefreshQueued = false;
                this.attempted.Clear();
                this.nextRequestAt = now;
            }
            if (this.pendingId is uint id)
            {
                if (ptr->ProgressAchievementId == id &&
                    ptr->ProgressRequestState == GameAchievement.AchievementState.Loaded)
                {
                    var progressNow = (ptr->ProgressCurrent, ptr->ProgressMax);
                    if (!this.progress.TryGetValue(id, out var oldProgress) || oldProgress != progressNow)
                    {
                        this.progress[id] = progressNow;
                        this.cacheDirty = true;
                    }
                    this.pendingId = null;
                    this.nextRequestAt = now.AddMilliseconds(120);
                }
                else if (now - this.pendingSince > TimeSpan.FromSeconds(3))
                {
                    this.attemptedHadTimeout = true;
                    this.log.Debug("[我不是猎神] 成就进度读取超时：{Id}（状态 {State}，当前请求 {Current}）",
                        id, ptr->ProgressRequestState, ptr->ProgressAchievementId);
                    this.pendingId = null;
                    this.nextRequestAt = now.AddMilliseconds(250);
                }
                return;
            }

            if (now < this.nextRequestAt) return;
            // Favourites are shown in the main/mini windows, so after a kill (and on first load)
            // refresh them first instead of waiting for the whole 67-achievement queue to cycle.
            var next = this.all
                .Where(a => !this.IsCompleted(a.Id) && !this.attempted.Contains(a.Id))
                .OrderByDescending(a => this.IsFavorite(a.Id))
                .ThenBy(a => a.Order)
                .ThenBy(a => a.Id)
                .FirstOrDefault();
            if (next == null)
            {
                if (this.attemptedHadTimeout)
                {
                    // A query can be dropped around zoning / plugin reload. Retry the whole
                    // set after a short pause instead of leaving those rows as "未完成" forever.
                    this.attempted.Clear();
                    this.attemptedHadTimeout = false;
                    this.nextRequestAt = now.AddSeconds(10);
                }
                return;
            }
            this.attempted.Add(next.Id);
            this.pendingId = next.Id;
            this.pendingSince = now;
            ptr->RequestAchievementProgress(next.Id);
        }
        catch (Exception ex)
        {
            if (!this.errorLogged)
            {
                this.errorLogged = true;
                this.log.Warning(ex, "[我不是猎神] 读取游戏成就状态失败；稍后会重试");
            }
            this.CompletionLoaded = false;
        }
        finally
        {
            this.SaveCacheIfDue();
        }
    }

    private void SaveCacheIfDue()
    {
        if (!this.cacheDirty || DateTime.UtcNow < this.nextCacheSaveAt) return;
        var entries = new List<HuntAchievementCacheEntry>();
        foreach (var achievement in this.all)
        {
            this.completed.TryGetValue(achievement.Id, out var isCompleted);
            this.progress.TryGetValue(achievement.Id, out var progress);
            if (!isCompleted && progress.Max == 0) continue;
            entries.Add(new HuntAchievementCacheEntry
            {
                Id = achievement.Id,
                Current = progress.Current,
                Max = progress.Max,
                Completed = isCompleted,
            });
        }
        this.config.HuntAchievementCache = entries;
        this.config.Save();
        this.cacheDirty = false;
        this.nextCacheSaveAt = DateTime.UtcNow.AddSeconds(2);
    }

    /// <summary>Persist the latest known progress before the plugin unloads.</summary>
    public void FlushCache()
    {
        if (!this.cacheDirty) return;
        this.nextCacheSaveAt = DateTime.MinValue;
        this.SaveCacheIfDue();
    }

    private void ResetRuntime()
    {
        // Keep the completed/progress caches as last-known values across loading screens.
        // Fresh game state replaces them as soon as the next reads complete.
        this.attempted.Clear();
        this.attemptedHadTimeout = false;
        this.pendingId = null;
        this.CompletionLoaded = false;
        this.nextRequestAt = DateTime.MinValue;
        this.nextListRequestAt = DateTime.MinValue;
        this.errorLogged = false;
        this.killRefreshQueued = false;
    }
}
