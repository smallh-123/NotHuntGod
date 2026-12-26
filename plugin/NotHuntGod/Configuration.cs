using Dalamud.Configuration;

namespace NotHuntGod;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

    public string Density { get; set; } = "m";

    public string SortMode { get; set; } = "fresh";

    public bool CrossDcAllowed { get; set; }

    public bool HuntNavexPathToNearbyEnabled { get; set; }

    public bool HuntNavexIgnoreFixedPoints { get; set; }

    public List<HuntWaitPoint> HuntNavexFixedPoints { get; set; } = [];

    public List<uint> FavoriteAchievements { get; set; } = [];

    public List<HuntAchievementCacheEntry> HuntAchievementCache { get; set; } = [];

    public bool HuntAlertsEnabled { get; set; }

    public bool HuntAlertToastEnabled { get; set; } = true;

    public bool HuntAlertWindowsSoundEnabled { get; set; } = true;

    public List<string> HuntAlertRanks { get; set; } = [];

    public List<string> HuntAlertVersions { get; set; } = [];

    public string HuntRecruitComment { get; set; } = string.Empty;

    public bool HuntRecruitLimitToWorld { get; set; }

    public bool HuntRecruitBlueMageSlotAndIl531 { get; set; }

    public bool HuntLeavePartyEnabled { get; set; } = true;

    public List<string> LiveRanks { get; set; } = [];

    public List<string> LiveVersions { get; set; } = [];

    public List<string> LiveDcs { get; set; } = [];

    public string LiveSearch { get; set; } = string.Empty;

    public string CodexFilter { get; set; } = "all";

    public string CodexSearch { get; set; } = string.Empty;

    public string MainViewMode { get; set; } = "live";

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
