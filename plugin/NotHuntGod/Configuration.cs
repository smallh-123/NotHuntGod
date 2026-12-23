using Dalamud.Configuration;

namespace NotHuntGod;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public string Density { get; set; } = "m";

    public string SortMode { get; set; } = "fresh";

    public bool CrossDcAllowed { get; set; }

    public List<uint> FavoriteAchievements { get; set; } = [];

    public bool HuntAlertsEnabled { get; set; }

    public bool HuntAlertSoundEnabled { get; set; } = true;

    public bool HuntAlertToastEnabled { get; set; } = true;

    public int HuntAlertSoundId { get; set; } = 1;

    public List<string> HuntAlertRanks { get; set; } = [];

    public List<string> HuntAlertVersions { get; set; } = [];

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
