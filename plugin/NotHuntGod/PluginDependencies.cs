using Dalamud.Plugin;

namespace NotHuntGod;

public enum PluginRequirementState
{
    Missing,
    InstalledButDisabled,
    Enabled,
}

public readonly record struct PluginRequirementStatus(
    string InternalName,
    string DisplayName,
    string Purpose,
    PluginRequirementState State,
    Version? Version);

/// <summary>
/// Dependency indicators for the About page. Detection follows NewFolder3's design:
/// inspect the plugin installer's InstalledPlugins list (InternalName + IsLoaded), refresh
/// periodically, and show a small status table without blocking any of the plugin's features.
/// </summary>
public static class PluginDependencies
{
    private static readonly (string InternalName, string DisplayName, string Purpose)[] Requirements =
    [
        ("OmniToolbox", "Omni Toolbox", "狩猎播报数据源（本地 IPC）"),
        ("Lifestream", "Lifestream", "跨服、区域与小水晶传送"),
        ("AetheryteLinkInChat", "Divination.AetheryteLinkInChat", "按最新坐标选择最近以太之晶"),
        ("Navex", "Navex", "到达后的自动寻路（寻路到附近）"),
    ];

    public static List<PluginRequirementStatus> Evaluate(IEnumerable<IExposedPlugin> installedPlugins)
    {
        var plugins = installedPlugins.ToList();
        var result = new List<PluginRequirementStatus>(Requirements.Length);
        foreach (var requirement in Requirements)
        {
            var matches = plugins
                .Where(plugin => string.Equals(plugin.InternalName, requirement.InternalName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 0)
            {
                result.Add(new PluginRequirementStatus(requirement.InternalName, requirement.DisplayName,
                    requirement.Purpose, PluginRequirementState.Missing, null));
                continue;
            }

            var loaded = matches.FirstOrDefault(plugin => plugin.IsLoaded);
            var chosen = loaded ?? matches[0];
            result.Add(new PluginRequirementStatus(requirement.InternalName, requirement.DisplayName,
                requirement.Purpose, loaded is null ? PluginRequirementState.InstalledButDisabled : PluginRequirementState.Enabled,
                chosen.Version));
        }
        return result;
    }
}
