using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace NotHuntGod;

/// <summary>
/// Loads the 47 real S-rank screenshot crops that sit next to the plugin DLL
/// under Assets/marks. Icons are cached as shared immediate textures and drawn
/// through the normal Dalamud texture provider; no game memory is involved.
/// </summary>
public sealed class HuntIcons
{
    private readonly ITextureProvider textures;
    private readonly string marksDirectory;
    private readonly Dictionary<string, ISharedImmediateTexture> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);

    public HuntIcons(ITextureProvider textures, string pluginDirectory)
    {
        this.textures = textures;
        this.marksDirectory = Path.Combine(pluginDirectory, "Assets", "marks");
    }

    public string Directory => this.marksDirectory;

    public bool TryGetHandle(string? artId, out ImTextureID handle)
    {
        handle = default;
        if (string.IsNullOrWhiteSpace(artId) || this.missing.Contains(artId))
            return false;

        if (!this.cache.TryGetValue(artId, out var shared))
        {
            var path = Path.Combine(this.marksDirectory, artId + ".webp");
            if (!File.Exists(path))
            {
                this.missing.Add(artId);
                return false;
            }

            try
            {
                shared = this.textures.GetFromFile(path);
                this.cache[artId] = shared;
            }
            catch
            {
                this.missing.Add(artId);
                return false;
            }
        }

        var wrap = shared?.GetWrapOrDefault();
        if (wrap is null)
            return false;

        handle = wrap.Handle;
        return !handle.IsNull;
    }
}
