using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NotHuntGod;

public sealed class WorldInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Dc { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

public sealed class WorldCatalog
{
    private readonly Dictionary<int, WorldInfo> byId;
    private readonly Dictionary<string, WorldInfo> byName;

    private WorldCatalog(List<WorldInfo> worlds)
    {
        this.All = worlds;
        this.byId = worlds.GroupBy(w => w.Id).ToDictionary(g => g.Key, g => g.First());
        this.byName = worlds.GroupBy(w => w.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    public IReadOnlyList<WorldInfo> All { get; }

    public static WorldCatalog Load(string file)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var worlds = JsonSerializer.Deserialize<List<WorldInfo>>(File.ReadAllText(file), options) ?? [];
        if (worlds.Count == 0)
            throw new InvalidDataException("worlds.json is empty: " + file);
        return new WorldCatalog(worlds);
    }

    public bool TryGet(int id, out WorldInfo info) => this.byId.TryGetValue(id, out info!);
    public bool TryGet(string name, out WorldInfo info) => this.byName.TryGetValue(name.Trim(), out info!);
}

public sealed class LiveSighting
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("rawId")] public int RawId { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "hunt";
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("worldId")] public int WorldId { get; set; }
    [JsonPropertyName("worldName")] public string WorldName { get; set; } = string.Empty;
    [JsonPropertyName("territoryId")] public int TerritoryId { get; set; }
    [JsonPropertyName("territoryName")] public string TerritoryName { get; set; } = string.Empty;
    [JsonPropertyName("instance")] public string Instance { get; set; } = string.Empty;
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonIgnore] public float WorldX { get; set; }
    [JsonIgnore] public float WorldY { get; set; }
    [JsonIgnore] public float WorldZ { get; set; }
    [JsonPropertyName("progress")] public int Progress { get; set; }
    [JsonPropertyName("lastUpdated")] public long LastUpdatedMs { get; set; }
    [JsonPropertyName("firstSeenAt")] public long FirstSeenAtMs { get; set; }
    [JsonPropertyName("isFinished")] public bool IsFinished { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("rank")] public string Rank { get; set; } = string.Empty;
    [JsonPropertyName("observationId")] public long ObservationId { get; set; }
    [JsonPropertyName("endedAt")] public long? EndedAtMs { get; set; }
    [JsonPropertyName("endedReason")] public string? EndedReason { get; set; }

    [JsonIgnore] public WorldInfo? World { get; set; }

    [JsonIgnore] public DateTimeOffset LastUpdated => DateTimeOffset.FromUnixTimeMilliseconds(this.LastUpdatedMs);
    [JsonIgnore] public DateTimeOffset FirstSeenAt => DateTimeOffset.FromUnixTimeMilliseconds(this.FirstSeenAtMs);
    [JsonIgnore] public int InstanceNumber => int.TryParse(this.Instance, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    [JsonIgnore] public string InstanceLabel => this.InstanceNumber > 0 ? $" · 分线 {this.InstanceNumber}" : string.Empty;
    [JsonIgnore] public string SourceLabel => string.Equals(this.Source, "omni", StringComparison.OrdinalIgnoreCase) ? "OmniToolbox 狩猎播报" : string.Equals(this.Source, "sonar", StringComparison.OrdinalIgnoreCase) ? "Sonar" : string.IsNullOrWhiteSpace(this.Source) ? "Garland Nest" : this.Source!;
}

public sealed class LiveSnapshotResponse
{
    public string Type { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public long Now { get; set; }
    public List<LiveSighting> Results { get; set; } = [];
}

public sealed class LiveSnapshot
{
    public LiveSnapshot(DateTimeOffset fetchedAt, DateTimeOffset serverNow, IReadOnlyList<LiveSighting> sightings)
    {
        this.FetchedAt = fetchedAt;
        this.ServerNow = serverNow;
        this.Sightings = sightings;
    }

    public DateTimeOffset FetchedAt { get; }
    public DateTimeOffset ServerNow { get; }
    public IReadOnlyList<LiveSighting> Sightings { get; }
}

public static class LiveSnapshotParser
{
    private static readonly HashSet<string> SupportedRanks = new(StringComparer.OrdinalIgnoreCase)
    {
        "S", "A", "B", "SS", "SSMinion",
    };

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static bool IsTrackedRank(string? rank) => !string.IsNullOrWhiteSpace(rank) && SupportedRanks.Contains(rank);

    /// <summary>
    /// Parses the public Garland Nest snapshot. It keeps hunt rows for every
    /// rank shown by the site's live table (S/A/B/SS/SSMinion) that are still
    /// in progress and belong to a known CN world. The per-row rank is kept
    /// so the simplified table can filter by rank without losing rows.
    /// </summary>
    public static LiveSnapshot Parse(string json, WorldCatalog worlds, DateTimeOffset fetchedAt)
    {
        var response = JsonSerializer.Deserialize<LiveSnapshotResponse>(json, Options)
            ?? throw new InvalidDataException("实时快照为空");
        if (!string.Equals(response.Type, "snapshot", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("实时快照响应类型异常：" + response.Type);

        var sightings = new List<LiveSighting>();
        foreach (var row in response.Results)
        {
            if (!string.Equals(row.Type, "hunt", StringComparison.OrdinalIgnoreCase)) continue;
            if (!SupportedRanks.Contains(row.Rank)) continue;
            if (row.IsFinished) continue;
            if (row.RawId <= 0 || row.WorldId <= 0) continue;
            if (!worlds.TryGet(row.WorldId, out var world)) continue;
            row.World = world;
            sightings.Add(row);
        }

        var serverNow = response.Now > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(response.Now)
            : fetchedAt;
        return new LiveSnapshot(fetchedAt, serverNow, sightings);
    }
}

public enum LiveFeedState
{
    Connecting,
    Online,
    Error,
}

public sealed record LiveFeedStatus(
    LiveFeedState State,
    string Message,
    DateTimeOffset? LastSuccess,
    long LastSnapshotNowMs,
    int LastSightingCount,
    string Endpoint);

public sealed class LiveHistoryEnvelope
{
    public int Count { get; set; }
    public List<LiveSighting> Results { get; set; } = [];
}
