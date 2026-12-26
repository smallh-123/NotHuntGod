using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotHuntGod;

public sealed class HuntEntry
{
    public string Id { get; set; } = string.Empty;
    public int SonarId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string En { get; set; } = string.Empty;
    public string Rank { get; set; } = "S";
    public string Zone { get; set; } = string.Empty;
    public string World { get; set; } = string.Empty;
    public string Dc { get; set; } = string.Empty;
    public string Exp { get; set; } = string.Empty;
    public float X { get; set; }
    public float Y { get; set; }
    public double BaseAge { get; set; }
    public double FoundAgo { get; set; }
    public int Hp { get; set; } = 100;
    public int Players { get; set; }
    public int Confirmers { get; set; }
    public double TravelSec { get; set; }
    public double VisitQueue { get; set; }
    public string Aetheryte { get; set; } = string.Empty;
    public string Art { get; set; } = string.Empty;
    public string A1 { get; set; } = "#5c8f67";
    public string A2 { get; set; } = "#1d352e";
    public int BaseOrder { get; set; }
    public bool Pinned { get; set; }
    public string LastKill { get; set; } = "—";
    public bool Active { get; set; }

    // Runtime state. These are never serialized back to hunts.json.
    [JsonIgnore] public DateTimeOffset AgeAt { get; set; }
    [JsonIgnore] public bool Muted { get; set; }
    [JsonIgnore] public bool IsNew { get; set; }
    [JsonIgnore] public bool Removed { get; set; }
    [JsonIgnore] public List<LiveSighting> LiveSightings { get; set; } = [];
    [JsonIgnore] public LiveSighting? PrimarySighting { get; set; }

    public HuntEntry CloneForRuntime(DateTimeOffset now)
    {
        var copy = (HuntEntry)MemberwiseClone();
        copy.AgeAt = now;
        copy.Muted = false;
        copy.IsNew = false;
        copy.Removed = false;
        copy.LiveSightings = [];
        copy.PrimarySighting = null;
        return copy;
    }
}

public enum ReachKind { Same, Dc, Xdc, Wait, Blocked, Inactive }
public enum ReachGroup { Ready, Wait, Blocked, Inactive }

public sealed record ReachResult(
    ReachKind Kind,
    ReachGroup Group,
    string Label,
    string EtaText,
    double? EtaSec,
    string Reason,
    string BlockKind = "");

public sealed class ViewSnapshot
{
    public required List<HuntEntry> Base { get; init; }
    public required List<HuntEntry> Searched { get; init; }
    public required Dictionary<string, ReachResult> Reach { get; init; }
    public required Dictionary<string, int> Counts { get; init; }
}

public sealed record RouteStep(string Title, string Sub, double? Seconds);

/// <summary>
/// Live state + reach engine. Live sightings come from the public Garland Nest
/// snapshot (which itself ingests Sonar). We only apply the freshness rules we
/// can actually evaluate: no queue/travel time is invented, and no countdown
/// is estimated. Reachability is evaluated from live sightings, the current
/// character's world/DC and the current settings.
/// </summary>
public sealed class HuntController
{
    public const double SameFreshSeconds = 300;
    public const double DcFreshSeconds = 300;
    public const double XdcFreshSeconds = 300;
    public const int DefaultWorldId = 1081; // 神意之地, only a pre-login fallback

    public static readonly string[] Expansions = ["ARR", "HW", "SB", "ShB", "EW", "DT"];
    public static readonly IReadOnlyDictionary<string, string> ExpansionNames = new Dictionary<string, string>
    {
        ["ARR"] = "重生之境", ["HW"] = "苍穹之禁城", ["SB"] = "红莲之狂潮",
        ["ShB"] = "暗影之逆焰", ["EW"] = "晓月之终途", ["DT"] = "金曦之遗辉",
    };
    private static readonly IReadOnlyDictionary<ReachGroup, int> GroupOrder = new Dictionary<ReachGroup, int>
    {
        [ReachGroup.Ready] = 0, [ReachGroup.Wait] = 1, [ReachGroup.Blocked] = 2, [ReachGroup.Inactive] = 3,
    };
    private static readonly IReadOnlyDictionary<ReachKind, int> ModeOrder = new Dictionary<ReachKind, int>
    {
        [ReachKind.Same] = 0, [ReachKind.Dc] = 1, [ReachKind.Xdc] = 2,
        [ReachKind.Wait] = 3, [ReachKind.Blocked] = 4, [ReachKind.Inactive] = 5,
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string dataFile;
    private readonly Configuration config;
    private readonly WorldCatalog worlds;
    private readonly MobCatalog mobs;

    public HuntController(string dataFile, WorldCatalog worlds, MobCatalog mobs, Configuration config)
    {
        this.dataFile = dataFile;
        this.worlds = worlds;
        this.mobs = mobs;
        this.config = config;
        this.MyWorld = worlds.All.FirstOrDefault(w => w.Id == DefaultWorldId) ?? worlds.All[0];
        this.Load();
        this.LiveRanks.Clear();
        foreach (var rank in this.config.LiveRanks ?? []) this.LiveRanks.Add(rank);
        this.LiveDcs.Clear();
        foreach (var dc in this.config.LiveDcs ?? []) this.LiveDcs.Add(dc);
        this.LiveVersions.Clear();
        foreach (var version in this.config.LiveVersions ?? []) this.LiveVersions.Add(version);
        this.LiveSearch = this.config.LiveSearch ?? string.Empty;
        this.Search = this.config.CodexSearch ?? string.Empty;
        this.Filter = this.config.CodexFilter is "alive" or "blocked" or "inactive" ? this.config.CodexFilter : "all";
        this.lastFilterSignature = this.FilterSignature();
    }

    public List<HuntEntry> Hunts { get; private set; } = [];
    public IReadOnlyList<WorldInfo> Worlds => this.worlds.All;
    public IReadOnlyList<LiveSighting> AllLiveSightings { get; private set; } = [];
    private readonly List<LiveSighting> vanishedSightings = [];
    public List<LiveSighting> TakeVanishedSightings()
    {
        var result = this.vanishedSightings.ToList();
        this.vanishedSightings.Clear();
        return result;
    }
    private readonly List<LiveSighting> appearedSightings = [];
    public List<LiveSighting> TakeAppearedSightings()
    {
        var result = this.appearedSightings.ToList();
        this.appearedSightings.Clear();
        return result;
    }
    private static string SightingKey(LiveSighting s) => $"{s.RawId}:{s.WorldId}:{s.FirstSeenAtMs}";
    public MobCatalog Mobs => this.mobs;
    public WorldInfo MyWorld { get; private set; }
    public bool CurrentWorldFromGame { get; private set; }
    public string CurrentWorld => this.MyWorld.Name;
    public string CurrentDc => this.MyWorld.Dc;
    public int CurrentWorldId => this.MyWorld.Id;
    public string Search { get; set; } = string.Empty;
    public string Filter { get; set; } = "all";
    public string Sort { get; set; } = "fresh";
    public string Density { get; set; } = "m";
    public string Tab { get; set; } = "S";
    public HashSet<string> LiveRanks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> LiveDcs { get; } = new(StringComparer.Ordinal);
    public HashSet<string> LiveVersions { get; } = new(StringComparer.Ordinal);
    public string LiveSearch { get; set; } = string.Empty;
    public string MainViewMode
    {
        get => this.config.MainViewMode == "codex" ? "codex" : "live";
        set
        {
            var normalized = value == "codex" ? "codex" : "live";
            if (this.config.MainViewMode == normalized) return;
            this.config.MainViewMode = normalized;
            this.config.Save();
        }
    }
    public string? SelectedId { get; set; }
    public bool CrossDcAllowed { get; set; }
    public HashSet<string> Collapsed { get; } = ["blocked", "inactive"];
    public DateTimeOffset LastSync { get; private set; } = DateTimeOffset.Now;
    public string? LoadError { get; private set; }
    private string lastFilterSignature = string.Empty;

    public bool SetCurrentWorldByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !this.worlds.TryGet(name, out var world))
            return false;
        this.MyWorld = world;
        this.CurrentWorldFromGame = true;
        return true;
    }

    public int PatchOf(int rawId) => this.mobs.TryGet(rawId, out var mob) ? mob.Patch : 0;

    public uint MapIdOf(int rawId) => this.mobs.TryGet(rawId, out var mob) ? (uint)mob.MapId : 0u;

    public HuntTravelTarget TravelTarget(LiveSighting sighting)
    {
        var territory = string.IsNullOrWhiteSpace(sighting.TerritoryName)
            ? (this.mobs.TryGet(sighting.RawId, out var mob) ? mob.TerritoryName : string.Empty)
            : sighting.TerritoryName;
        return new HuntTravelTarget(
            (uint)sighting.TerritoryId,
            this.MapIdOf(sighting.RawId),
            sighting.X,
            sighting.Y,
            (uint)sighting.WorldId,
            sighting.World?.Name ?? sighting.WorldName.Trim(),
            territory)
        {
            WorldX = sighting.WorldX,
            WorldY = sighting.WorldY,
            WorldZ = sighting.WorldZ,
            Rank = sighting.Rank,
        };
    }

    public HuntEntry? FindHuntBySonarId(int rawId) =>
        rawId <= 0 ? null : this.Hunts.FirstOrDefault(h => h.SonarId == rawId);

    public static string PatchLabel(int patch) => patch > 0 ? patch + ".0" : "—";

    /// <summary>Rank / original-DC / version / text filters for the live list (OR within each group, AND across groups).</summary>
    public List<LiveSighting> FilterLiveSightings(string search)
        => this.FilterLiveSightings(this.LiveRanks, this.LiveDcs, this.LiveVersions, search);

    public List<LiveSighting> FilterLiveSightings(
        IReadOnlyCollection<string> ranks,
        IReadOnlyCollection<string> dcs,
        IReadOnlyCollection<string> versions,
        string search)
    {
        IEnumerable<LiveSighting> rows = this.AllLiveSightings;
        if (ranks.Count > 0)
            rows = rows.Where(s => ranks.Contains(s.Rank, StringComparer.OrdinalIgnoreCase) ||
                                   (ranks.Contains("S", StringComparer.OrdinalIgnoreCase) && IsSClassRank(s.Rank)));
        if (dcs.Count > 0)
            rows = rows.Where(s => s.World is not null && dcs.Contains(s.World.Dc));
        if (versions.Count > 0)
            rows = rows.Where(s => versions.Contains(PatchLabel(this.PatchOf(s.RawId))));

        var query = Normalize(search);
        if (query.Length > 0)
            rows = rows.Where(s => this.LiveSearchHaystack(s).Contains(query, StringComparison.Ordinal));

        return rows.OrderByDescending(s => s.LastUpdatedMs).ThenBy(s => s.Name, StringComparer.Ordinal).ThenBy(s => s.WorldId).ToList();
    }

    /// <summary>Convenience wrapper for the old single-value tests: "all" means no restriction in that group.</summary>
    public List<LiveSighting> FilterLiveSightings(string rank, string dc, string version, string search)
        => this.FilterLiveSightings(
            rank == "all" ? Array.Empty<string>() : [rank],
            dc == "all" ? Array.Empty<string>() : [dc],
            version == "all" ? Array.Empty<string>() : [version],
            search);

    /// <summary>The compact window applies the shared filters and omits blocked S-class rows.</summary>
    public List<LiveSighting> FilterMiniSightings()
    {
        return this.FilterLiveSightings(this.LiveSearch)
            .Where(s => !IsSClassRank(s.Rank) || this.ReachSighting(s).Kind != ReachKind.Blocked)
            .ToList();
    }

    public string LiveSearchHaystack(LiveSighting sighting)
    {
        var world = sighting.World?.Name ?? sighting.WorldName;
        var territory = string.IsNullOrWhiteSpace(sighting.TerritoryName)
            ? (this.mobs.TryGet(sighting.RawId, out var mob) ? mob.TerritoryName : string.Empty)
            : sighting.TerritoryName;
        return Normalize(
            $"{sighting.Name} {world} {territory} {sighting.World?.Dc} {RankLabel(sighting.Rank)} {PatchLabel(this.PatchOf(sighting.RawId))}");
    }

    public static string RankLabel(string rank) => rank switch
    {
        "SSMinion" => "SS 小怪",
        "SS" => "SS",
        _ => rank,
    };

    /// <summary>SS / SSMinion are handled as part of the S class in filters, reach and summaries.</summary>
    public static bool IsSClassRank(string? rank) => rank is "S" or "SS" or "SSMinion";

    public void Load()
    {
        try
        {
            var json = File.ReadAllText(this.dataFile, Encoding.UTF8);
            var defs = JsonSerializer.Deserialize<List<HuntEntry>>(json, JsonOptions) ?? [];
            var now = DateTimeOffset.UtcNow;
            this.Hunts = defs.Select(h => h.CloneForRuntime(now)).ToList();
            foreach (var hunt in this.Hunts)
            {
                hunt.Active = false;
                hunt.BaseAge = 0;
                hunt.FoundAgo = 0;
                hunt.Players = 0;
                hunt.Confirmers = 0;
                hunt.LiveSightings = [];
                hunt.PrimarySighting = null;
            }
            this.AllLiveSightings = [];
            this.LastSync = now;
            this.LoadError = null;
        }
        catch (Exception ex)
        {
            this.Hunts = [];
            this.LoadError = $"{ex.GetType().Name}: {ex.Message}";
            throw;
        }

        this.Search = string.Empty;
        this.Filter = "all";
        this.SelectedId = null;
        this.CrossDcAllowed = this.config.CrossDcAllowed;
        this.Sort = ValidSort(this.config.SortMode);
        this.Density = ValidDensity(this.config.Density);
    }

    public static string ValidSort(string? value) => value is "fresh" or "found" or "zone" or "rankver" ? value : "fresh";
    public static string ValidDensity(string? value) => value is "s" or "l" ? value : "m";

    public double AgeOf(HuntEntry h) =>
        Math.Max(0, h.BaseAge + (DateTimeOffset.UtcNow - h.AgeAt).TotalSeconds);

    public ReachResult Reach(HuntEntry h)
    {
        if (!h.Active)
            return InactiveResult();

        return this.EvaluateLive(h.World, h.Dc, this.AgeOf(h), h.Hp);
    }

    /// <summary>Row-specific reach for a live S sighting in the simplified table.</summary>
    public ReachResult ReachSighting(LiveSighting sighting)
    {
        var world = sighting.World?.Name ?? sighting.WorldName.Trim();
        var dc = sighting.World?.Dc ?? string.Empty;
        var age = Math.Max(0, (DateTimeOffset.UtcNow - sighting.LastUpdated).TotalSeconds);
        return this.EvaluateLive(world, dc, age, sighting.Progress);
    }

    private static ReachResult InactiveResult() => new(ReachKind.Inactive, ReachGroup.Inactive,
        "暂无情报", "等待目击", null,
        "本轮实时快照还没有这只 S 级的存活目击。它仍保留在全量 47 只 S怪图鉴里；收到新目击后会按当前角色所在服务器重新判定。");

    private ReachResult EvaluateLive(string world, string dc, double age, int hp)
    {
        var sameWorld = world == this.CurrentWorld;
        var sameDc = dc == this.CurrentDc;
        var pulledTail = hp < 100 ? $" 目标已开怪（{hp}% HP），按当前信息仍可按此路线尝试，注意风险。" : string.Empty;

        if (sameWorld)
        {
            if (age <= SameFreshSeconds)
            {
                return new ReachResult(ReachKind.Same, ReachGroup.Ready, "存活 · 同服",
                    FmtShortAge(age), null,
                    $"你与目标同服。实时快照在 {FmtAge(age)} 更新过目标位置，处于同服 {FreshThresholdText(ReachKind.Same)}阈值内。{pulledTail}");
            }
            return new ReachResult(ReachKind.Wait, ReachGroup.Wait, "存活 · 信息较旧", "情报过期", null,
                $"最后确认在 {FmtAge(age)}，超过同服的 {FreshThresholdText(ReachKind.Same)}信息过旧阈值。先等平台下一轮快照确认，再决定是否出发。");
        }

        if (sameDc)
        {
            if (age <= DcFreshSeconds)
            {
                return new ReachResult(ReachKind.Dc, ReachGroup.Ready, "存活 · 跨服",
                    FmtShortAge(age), null,
                    $"同大区跨服可达：实时快照在 {FmtAge(age)} 更新过目标位置，处于跨服 {FreshThresholdText(ReachKind.Dc)}阈值内。平台不提供跨服排队时间，排队以游戏内为准。{pulledTail}");
            }
            return new ReachResult(ReachKind.Wait, ReachGroup.Wait, "存活 · 信息较旧", "情报过期", null,
                $"最后确认在 {FmtAge(age)}，超过跨服的 {FreshThresholdText(ReachKind.Dc)}信息过旧阈值。先等平台下一轮快照确认，再决定是否访问 {world}。");
        }

        if (!this.CrossDcAllowed)
        {
            return new ReachResult(ReachKind.Blocked, ReachGroup.Blocked, "去不了", "跨服未开", null,
                "跨大区远行在出发条件中处于关闭状态。开启后，这只 S 级才会按跨服路线重新判定。", "cross-off");
        }
        if (age <= XdcFreshSeconds)
        {
                return new ReachResult(ReachKind.Xdc, ReachGroup.Ready, "存活 · 跨服",
                FmtShortAge(age), null,
                $"跨大区远行已开启：实时快照在 {FmtAge(age)} 更新过目标位置，处于跨服 {FreshThresholdText(ReachKind.Xdc)}阈值内。平台不提供跨服排队 / 耗时，排队以游戏内为准。{pulledTail}");
        }
        return new ReachResult(ReachKind.Wait, ReachGroup.Wait, "存活 · 信息较旧", "情报过期", null,
            $"最后确认在 {FmtAge(age)}，超过跨服的 {FreshThresholdText(ReachKind.Xdc)}信息过旧阈值。跨服成本更高，先等平台下一轮快照确认再出发。");
    }

    public ViewSnapshot BuildView()
    {
        var baseList = this.Hunts.Where(h => !h.Removed).ToList();
        var q = Normalize(this.Search);
        var searched = string.IsNullOrEmpty(q)
            ? baseList.ToList()
            : baseList.Where(h => this.SearchHaystack(h).Contains(q, StringComparison.Ordinal)).ToList();
        var reach = new Dictionary<string, ReachResult>();
        var counts = new Dictionary<string, int> { ["all"] = searched.Count, ["alive"] = 0, ["ready"] = 0, ["wait"] = 0, ["blocked"] = 0, ["inactive"] = 0 };
        foreach (var h in searched)
        {
            var r = this.Reach(h);
            reach[h.Id] = r;
            var key = r.Group switch
            {
                ReachGroup.Ready => "ready",
                ReachGroup.Wait => "wait",
                ReachGroup.Blocked => "blocked",
                _ => "inactive",
            };
            counts[key]++;
            if (r.Group is ReachGroup.Ready or ReachGroup.Wait) counts["alive"]++;
        }
        return new ViewSnapshot { Base = baseList, Searched = searched, Reach = reach, Counts = counts };
    }

    public (int Same, int Dc, int Xdc, int Wait, int Blocked, int Inactive, int Ready) Summarize()
    {
        int same = 0, dc = 0, xdc = 0, wait = 0, blocked = 0, inactive = 0;
        foreach (var h in this.Hunts.Where(x => !x.Removed))
        {
            var r = this.Reach(h);
            switch (r.Kind)
            {
                case ReachKind.Same: same++; break;
                case ReachKind.Dc: dc++; break;
                case ReachKind.Xdc: xdc++; break;
                case ReachKind.Wait: wait++; break;
                case ReachKind.Blocked: blocked++; break;
                case ReachKind.Inactive: inactive++; break;
            }
        }
        return (same, dc, xdc, wait, blocked, inactive, same + dc + xdc);
    }

    /// <summary>S-class summary: the 47 S codex plus live SS / SSMinion sightings treated as S.</summary>
    public (int Same, int Dc, int Xdc, int Wait, int Blocked, int Inactive, int Ready) SummarizeSClass()
    {
        var (same, dc, xdc, wait, blocked, inactive, _) = this.Summarize();
        foreach (var sighting in this.AllLiveSightings.Where(s => s.Rank != "S" && IsSClassRank(s.Rank)))
        {
            switch (this.ReachSighting(sighting).Kind)
            {
                case ReachKind.Same: same++; break;
                case ReachKind.Dc: dc++; break;
                case ReachKind.Xdc: xdc++; break;
                case ReachKind.Wait: wait++; break;
                case ReachKind.Blocked: blocked++; break;
            }
        }
        return (same, dc, xdc, wait, blocked, inactive, same + dc + xdc);
    }

    public List<HuntEntry> SortForDisplay(IEnumerable<HuntEntry> source)
    {
        var items = source.ToList();
        if (this.Sort == "fresh")
            return items.OrderBy(h => h.Pinned ? 0 : 1).ThenBy(this.AgeOf).ThenBy(h => h.BaseOrder).ThenBy(h => h.Id).ToList();
        if (this.Sort == "found")
            return items.OrderBy(h => h.Pinned ? 0 : 1).ThenBy(h => h.FoundAgo).ThenBy(h => h.BaseOrder).ThenBy(h => h.Id).ToList();
        if (this.Sort == "zone")
            return items.OrderBy(h => h.Pinned ? 0 : 1)
                .ThenBy(h => Array.IndexOf(Expansions, h.Exp)).ThenBy(h => h.Zone, StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), false))
                .ThenBy(h => h.World, StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), false))
                .ThenBy(h => h.BaseOrder).ThenBy(h => h.Id).ToList();
        if (this.Sort == "rankver")
            return items.OrderBy(h => h.Pinned ? 0 : 1)
                .ThenBy(h => RankSortOrder(h.Rank))
                .ThenByDescending(h => Array.IndexOf(Expansions, h.Exp))
                .ThenBy(h => h.BaseOrder).ThenBy(h => h.Id).ToList();
        return items.OrderBy(h => h.Pinned ? 0 : 1)
            .ThenBy(this.AgeOf).ThenBy(h => h.BaseOrder).ThenBy(h => h.Id).ToList();
    }

    private static int RankSortOrder(string? rank) => IsSClassRank(rank) ? 0 : rank switch
    {
        "A" => 1,
        "B" => 2,
        _ => 3,
    };

    /// <summary>
    /// Replaces all live state with one Garland Nest snapshot. Every one of the
    /// 47 S-rank entries stays present; entries without a live S sighting go
    /// back to "暂无情报". Nothing is simulated.
    /// </summary>
    public void ApplyLiveSnapshot(LiveSnapshot snapshot)
    {
        var previous = this.AllLiveSightings;
        var nextKeys = snapshot.Sightings.Select(SightingKey).ToHashSet(StringComparer.Ordinal);
        this.vanishedSightings.AddRange(previous.Where(s => !nextKeys.Contains(SightingKey(s))));
        var previousKeys = previous.Select(SightingKey).ToHashSet(StringComparer.Ordinal);
        this.appearedSightings.AddRange(snapshot.Sightings.Where(s => !previousKeys.Contains(SightingKey(s))));
        this.AllLiveSightings = snapshot.Sightings;

        var bySonarId = this.Hunts
            .Where(h => h.SonarId > 0)
            .GroupBy(h => h.SonarId)
            .ToDictionary(g => g.Key, g => g.First());

        var groups = snapshot.Sightings
            .Where(s => s.RawId > 0 && s.World is not null && bySonarId.ContainsKey(s.RawId))
            .GroupBy(s => s.RawId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.LastUpdatedMs).ToList());

        var now = DateTimeOffset.UtcNow;
        foreach (var hunt in this.Hunts)
        {
            hunt.Active = false;
            hunt.BaseAge = 0;
            hunt.AgeAt = now;
            hunt.World = string.Empty;
            hunt.Dc = string.Empty;
            hunt.X = 0f;
            hunt.Y = 0f;
            hunt.Hp = 100;
            hunt.Players = 0;
            hunt.Confirmers = 0;
            hunt.FoundAgo = 0;
            hunt.IsNew = false;
            hunt.LastKill = "—";
            hunt.LiveSightings = [];
            hunt.PrimarySighting = null;

            if (!groups.TryGetValue(hunt.SonarId, out var sightings))
                continue;

            hunt.LiveSightings = sightings;
            var primary = this.SelectPrimarySighting(sightings, now);
            hunt.PrimarySighting = primary;
            hunt.Active = true;
            hunt.World = primary.World?.Name ?? primary.WorldName.Trim();
            hunt.Dc = primary.World?.Dc ?? string.Empty;
            hunt.X = primary.X;
            hunt.Y = primary.Y;
            hunt.Hp = Math.Clamp(primary.Progress, 0, 100);
            if (!string.IsNullOrWhiteSpace(primary.TerritoryName))
                hunt.Zone = primary.TerritoryName.Trim();
            hunt.AgeAt = primary.LastUpdated;
            hunt.FoundAgo = Math.Max(0, (now - primary.FirstSeenAt).TotalSeconds);
            hunt.IsNew = hunt.FoundAgo < 90;
        }

        this.LastSync = now;
    }

    private LiveSighting SelectPrimarySighting(IReadOnlyList<LiveSighting> sightings, DateTimeOffset now)
    {
        return sightings
            .OrderBy(s => this.PrimaryScore(s, now))
            .ThenByDescending(s => s.LastUpdatedMs)
            .First();
    }

    private int PrimaryScore(LiveSighting sighting, DateTimeOffset now)
    {
        var age = Math.Max(0, (now - sighting.LastUpdated).TotalSeconds);
        var sameWorld = sighting.WorldId == this.CurrentWorldId;
        var sameDc = sighting.World?.Dc == this.CurrentDc;
        var fresh = sameWorld
            ? age <= SameFreshSeconds
            : sameDc
                ? age <= DcFreshSeconds
                : this.CrossDcAllowed && age <= XdcFreshSeconds;

        if (fresh)
            return sameWorld ? 0 : sameDc ? 1 : 2;
        if (!sameDc && !this.CrossDcAllowed)
            return 6;
        return sameWorld ? 3 : sameDc ? 4 : 5;
    }

    public void ToggleCrossDc(bool value)
    {
        this.CrossDcAllowed = value;
        this.config.CrossDcAllowed = value;
        this.config.Save();
    }

    public void SetDensity(string density)
    {
        this.Density = ValidDensity(density);
        this.config.Density = this.Density;
        this.config.Save();
    }

    public void SetSort(string sort)
    {
        this.Sort = ValidSort(sort);
        this.config.SortMode = this.Sort;
        this.config.Save();
    }

    private string FilterSignature() =>
        string.Join(",", this.LiveRanks.OrderBy(value => value, StringComparer.Ordinal)) + "|" +
        string.Join(",", this.LiveDcs.OrderBy(value => value, StringComparer.Ordinal)) + "|" +
        string.Join(",", this.LiveVersions.OrderBy(value => value, StringComparer.Ordinal)) + "|" +
        this.LiveSearch + "|" + this.Search + "|" + this.Filter;

    /// <summary>
    /// Persist the live/codex filter buttons after a change. Called cheaply every framework
    /// update; the configuration is only written when the combined signature actually changes.
    /// </summary>
    public void PersistFilterStateIfChanged()
    {
        var signature = this.FilterSignature();
        if (signature == this.lastFilterSignature) return;
        this.config.LiveRanks = this.LiveRanks.OrderBy(value => value, StringComparer.Ordinal).ToList();
        this.config.LiveDcs = this.LiveDcs.OrderBy(value => value, StringComparer.Ordinal).ToList();
        this.config.LiveVersions = this.LiveVersions.OrderBy(value => value, StringComparer.Ordinal).ToList();
        this.config.LiveSearch = this.LiveSearch;
        this.config.CodexSearch = this.Search;
        this.config.CodexFilter = this.Filter;
        this.config.Save();
        this.lastFilterSignature = signature;
    }

    public bool CanCollapse(ReachGroup group)
    {
        if (group is not (ReachGroup.Blocked or ReachGroup.Inactive)) return false;
        var key = group == ReachGroup.Blocked ? "blocked" : "inactive";
        return this.Filter != key && string.IsNullOrWhiteSpace(this.Search);
    }

    public (List<RouteStep> Steps, double? Total, string FootNote) BuildRoute(HuntEntry h, ReachResult r)
    {
        var sameWorld = h.World == this.CurrentWorld;
        var sameDc = h.Dc == this.CurrentDc;
        var primary = h.PrimarySighting;
        var steps = new List<RouteStep>();

        if (sameWorld)
        {
            steps.Add(new RouteStep($"传送 · {h.Zone}", $"以太之晶参考：{h.Aetheryte}", null));
            steps.Add(new RouteStep($"从 {h.Aetheryte} 出发", "前往标记坐标，留意地图高低差。", null));
        }
        else
        {
            if (!sameDc)
                steps.Add(new RouteStep($"跨大区远行 · {h.Dc}", "在游戏内使用跨大区远行；平台不提供跨服排队或耗时，请以游戏内为准。", null));
            steps.Add(new RouteStep($"访问 {h.World}", "同大区跨服前往；排队情况以游戏内为准。", null));
            steps.Add(new RouteStep($"传送 · {h.Zone}", $"以太之晶参考：{h.Aetheryte}", null));
            steps.Add(new RouteStep($"从 {h.Aetheryte} 出发", "进入地图后前往标记坐标，注意地图分层。", null));
        }

        var instanceText = primary?.InstanceLabel ?? string.Empty;
        steps.Add(new RouteStep($"到达 X:{h.X:0.0} Y:{h.Y:0.0}",
            $"{(h.Hp < 100 ? $"目标已开怪，{h.Hp}% HP" : "目标满血")} · 已确认{instanceText}", null));

        var foot = string.Empty;
        if (r.Group == ReachGroup.Wait)
            foot = "路线本身不用改；只是最后确认已过期。等下一轮快照或手动刷新后再决定是否出发。";
        else if (r.Group == ReachGroup.Blocked && r.BlockKind == "cross-off")
            foot = "跨服远行当前关闭，以下仅作路线参考，不计入路线判断。";
        else
            foot = "平台只提供位置与新鲜度；不提供排队时间、剩余击杀时间或 ETA，本插件不编造这些数字。";

        return (steps, null, foot);
    }

    public string SearchHaystack(HuntEntry h)
    {
        var expName = ExpansionNames.TryGetValue(h.Exp, out var n) ? n : h.Exp;
        return Normalize($"{h.Name} {h.En} {h.Zone} {h.World} {h.Dc} {expName} S级 恶名精英");
    }

    public static string Normalize(string value) =>
        string.Concat((value ?? string.Empty).Trim().ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)));

    public static string FreshThresholdText(ReachKind kind) => FormatFreshThreshold(kind switch
    {
        ReachKind.Same => SameFreshSeconds,
        ReachKind.Dc => DcFreshSeconds,
        ReachKind.Xdc => XdcFreshSeconds,
        _ => 0,
    });

    private static string FormatFreshThreshold(double seconds)
    {
        if (seconds <= 0) return "—";
        if (seconds >= 60 && seconds % 60 == 0) return $"{seconds / 60:0} 分钟";
        return $"{seconds:0} 秒";
    }

    public static string FmtAge(double seconds)
    {
        var sec = Math.Max(0, (int)seconds);
        if (sec < 60) return $"{sec} 秒前确认";
        var m = sec / 60;
        var s = sec % 60;
        if (m < 60) return s > 0 ? $"{m} 分 {s} 秒前确认" : $"{m} 分钟前确认";
        var hr = m / 60;
        var mm = m % 60;
        return mm > 0 ? $"{hr} 小时 {mm} 分前确认" : $"{hr} 小时前确认";
    }

    public static string FmtAgo(double seconds)
    {
        var sec = Math.Max(0, (int)seconds);
        if (sec < 60) return $"{sec} 秒前";
        var m = sec / 60;
        var s = sec % 60;
        return s > 0 ? $"{m} 分 {s} 秒前" : $"{m} 分钟前";
    }

    public static string FmtShortAge(double seconds)
    {
        var sec = Math.Max(0, (int)seconds);
        if (sec < 10) return "刚刚确认";
        if (sec < 60) return $"{sec} 秒前";
        if (sec < 3600) return $"{sec / 60} 分前";
        return $"{sec / 3600} 小时前";
    }

    public static string FmtDuration(double seconds)
    {
        var sec = Math.Max(0, (int)Math.Round(seconds));
        if (sec < 60) return $"{sec} 秒";
        var m = sec / 60;
        var s = sec % 60;
        return s > 0 ? $"{m} 分 {s} 秒" : $"{m} 分钟";
    }

    public static string FmtClock(double seconds)
    {
        var sec = Math.Max(0, (int)Math.Round(seconds));
        return $"{sec / 60}:{sec % 60:00}";
    }

    public static string TimeOfDay(DateTimeOffset ts) => ts.ToLocalTime().ToString("HH:mm:ss");
}
