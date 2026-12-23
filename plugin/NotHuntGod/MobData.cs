using System.Text.Json;

namespace NotHuntGod;

public sealed class MobInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Rank { get; set; } = string.Empty;
    public int Patch { get; set; }
    public int TerritoryId { get; set; }
    public string TerritoryName { get; set; } = string.Empty;
    public int MapId { get; set; }
}

/// <summary>
/// The 207 CN hunt monsters from Garland Nest's public /api/hunts/mobs
/// catalog: B/A/S/SS/SSMinion with their patch, territory and display names.
/// It supplies the rank / version / DC filter metadata for live rows.
/// </summary>
public sealed class MobCatalog
{
    private readonly Dictionary<int, MobInfo> byId;

    private MobCatalog(List<MobInfo> mobs)
    {
        this.All = mobs;
        this.byId = mobs.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
    }

    public IReadOnlyList<MobInfo> All { get; }

    public static MobCatalog Load(string file)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var mobs = JsonSerializer.Deserialize<List<MobInfo>>(File.ReadAllText(file), options) ?? [];
        if (mobs.Count == 0)
            throw new InvalidDataException("mobs.json is empty: " + file);
        return new MobCatalog(mobs);
    }

    public bool TryGet(int id, out MobInfo info) => this.byId.TryGetValue(id, out info!);
}
