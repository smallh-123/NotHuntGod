using Dalamud.Plugin.Services;

namespace NotHuntGod;

/// <summary>
/// Announces hunt sightings that appear in a new snapshot. A sighting is announced
/// only on its first appearance; later polls while it remains present are ignored.
/// </summary>
public sealed class HuntAlertService : IDisposable
{
    public const int MinSoundId = 1;
    public const int MaxSoundId = 16;

    private readonly HuntController controller;
    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly WindowsTrayNotifier tray = new();
    private readonly HashSet<string> knownSightings = new(StringComparer.Ordinal);
    private bool initialized;

    public HuntAlertService(HuntController controller, Configuration config, IPluginLog log)
    {
        this.controller = controller;
        this.config = config;
        this.log = log;
        this.config.HuntAlertRanks ??= [];
        this.config.HuntAlertVersions ??= [];
        this.config.HuntAlertSoundId = Math.Clamp(this.config.HuntAlertSoundId, MinSoundId, MaxSoundId);
    }

    public Configuration Config => this.config;

    public string LastAlert { get; private set; } = string.Empty;

    public static string SoundLabel(int id) => $"se.{Math.Clamp(id, MinSoundId, MaxSoundId)}";

    public void OnAppeared(IReadOnlyList<LiveSighting> sightings)
    {
        var firstPage = !this.initialized;
        if (firstPage)
            this.initialized = true;

        var matches = new List<LiveSighting>();
        foreach (var sighting in sightings)
        {
            if (!this.knownSightings.Add(KeyOf(sighting))) continue;
            // The first snapshot is a baseline: things already on screen must not alert.
            if (firstPage || !this.config.HuntAlertsEnabled) continue;
            if (!Plugin.PlayerState.IsLoaded || !this.Matches(sighting)) continue;
            matches.Add(sighting);
        }

        if (matches.Count == 0) return;
        foreach (var sighting in matches)
            this.Announce(sighting);
        if (this.config.HuntAlertSoundEnabled)
            this.PlaySound(this.config.HuntAlertSoundId);
    }

    public bool Matches(LiveSighting sighting)
    {
        var ranks = this.config.HuntAlertRanks;
        var rankMatches = ranks.Count == 0 ||
                          ranks.Contains(sighting.Rank, StringComparer.OrdinalIgnoreCase) ||
                          (ranks.Contains("S", StringComparer.OrdinalIgnoreCase) &&
                           HuntController.IsSClassRank(sighting.Rank));
        if (!rankMatches) return false;

        var versions = this.config.HuntAlertVersions;
        if (versions.Count == 0) return true;
        var version = HuntController.PatchLabel(this.controller.PatchOf(sighting.RawId));
        return versions.Contains(version, StringComparer.OrdinalIgnoreCase);
    }

    public void PlaySound(int soundId)
    {
        soundId = Math.Clamp(soundId, MinSoundId, MaxSoundId);
        try
        {
            unsafe
            {
                // Chat SFX se.1–se.16 are the same sounds used by macro <se.1>…<se.16>.
                FFXIVClientStructs.FFXIV.Client.UI.UIGlobals.PlayChatSoundEffect((uint)soundId);
            }
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 播放游戏提示音失败（se.{SoundId}）", soundId);
        }
    }

    private void Announce(LiveSighting sighting)
    {
        var rank = HuntController.RankLabel(sighting.Rank);
        var version = HuntController.PatchLabel(this.controller.PatchOf(sighting.RawId));
        var world = sighting.World?.Name ?? sighting.WorldName;
        var territory = string.IsNullOrWhiteSpace(sighting.TerritoryName) ? "未知区域" : sighting.TerritoryName.Trim();
        var detail = $"等阶：{rank} · 名字：{sighting.Name} · 版本：{version} · {world} · {territory}";
        this.LastAlert = detail;
        this.log.Information("[我不是猎神] 出现提示：{Detail}", detail);

        if (!this.config.HuntAlertToastEnabled) return;
        try
        {
            this.tray.Show($"我不是猎神 · {rank} {sighting.Name}", detail);
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 发送 Windows 通知失败");
        }
    }

    private static string KeyOf(LiveSighting sighting) =>
        $"{sighting.RawId}:{sighting.WorldId}:{sighting.FirstSeenAtMs}";

    public void Dispose() => this.tray.Dispose();

    /// <summary>A minimal Windows notification-area balloon, created only when needed.</summary>
    private sealed class WindowsTrayNotifier : IDisposable
    {
        private System.Windows.Forms.NotifyIcon? icon;

        public void Show(string title, string text)
        {
            this.icon ??= new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Information,
                Text = "我不是猎神",
                Visible = true,
            };
            this.icon.BalloonTipTitle = title;
            this.icon.BalloonTipText = text;
            this.icon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Info;
            this.icon.ShowBalloonTip(5000);
        }

        public void Dispose()
        {
            if (this.icon is null) return;
            this.icon.Visible = false;
            this.icon.Dispose();
            this.icon = null;
        }
    }
}
