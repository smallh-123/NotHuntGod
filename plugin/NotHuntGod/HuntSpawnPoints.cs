using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin.Services;

namespace NotHuntGod;

/// <summary>One S-rank spawn point (map coordinates) from the bundled S-only library.</summary>
public sealed record HuntSpawnPoint(int TerritoryId, string TerritoryName, int Index, Vector2 MapPosition,
    string Rank = "S");

public sealed class HuntSpawnPointLibrary
{
    private readonly Dictionary<int, List<HuntSpawnPoint>> territories;

    private HuntSpawnPointLibrary(string source, Dictionary<int, List<HuntSpawnPoint>> territories)
    {
        this.Source = source;
        this.territories = territories;
        this.TerritoryCount = territories.Count;
        this.PointCount = territories.Values.Sum(points => points.Count);
    }

    public string Source { get; }
    public int TerritoryCount { get; }
    public int PointCount { get; }
    public IEnumerable<int> TerritoryIds => this.territories.Keys;

    public static HuntSpawnPointLibrary Load(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var source = root.TryGetProperty("source", out var sourceProperty) ? sourceProperty.GetString() ?? string.Empty : string.Empty;
        var rank = root.TryGetProperty("rank", out var rankProperty) ? rankProperty.GetString() ?? "S" : "S";
        var territories = new Dictionary<int, List<HuntSpawnPoint>>();
        foreach (var territory in root.GetProperty("territories").EnumerateArray())
        {
            var territoryId = territory.GetProperty("territoryId").GetInt32();
            var name = territory.GetProperty("name").GetString() ?? territoryId.ToString();
            var points = new List<HuntSpawnPoint>();
            var index = 0;
            foreach (var pair in territory.GetProperty("points").EnumerateArray())
            {
                if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2) continue;
                points.Add(new HuntSpawnPoint(territoryId, name, index++,
                    new Vector2(pair[0].GetSingle(), pair[1].GetSingle()), rank));
            }
            territories[territoryId] = points;
        }
        return new HuntSpawnPointLibrary(source, territories);
    }

    public static HuntSpawnPointLibrary Empty() => new(string.Empty, []);

    public static HuntSpawnPointLibrary Combine(params HuntSpawnPointLibrary[] libraries)
    {
        var source = string.Join(" | ", libraries.Select(library => library.Source).Where(s => !string.IsNullOrWhiteSpace(s)));
        var combined = new Dictionary<int, List<HuntSpawnPoint>>();
        foreach (var library in libraries)
        {
            foreach (var (territoryId, points) in library.territories)
            {
                if (!combined.TryGetValue(territoryId, out var list))
                    combined[territoryId] = list = [];
                list.AddRange(points);
            }
        }
        return new HuntSpawnPointLibrary(source, combined);
    }

    public IReadOnlyList<HuntSpawnPoint> GetPoints(int territoryId, string? rank = null) =>
        this.territories.TryGetValue(territoryId, out var points)
            ? (rank is null ? points : points.Where(p => string.Equals(p.Rank, rank, StringComparison.OrdinalIgnoreCase)).ToList())
            : [];

    public HuntSpawnPoint? FindNearest(int territoryId, Vector2 mapPosition, string? rank = null)
    {
        if (!this.territories.TryGetValue(territoryId, out var points) || points.Count == 0) return null;
        return points.Where(p => rank is null || string.Equals(p.Rank, rank, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => Vector2.DistanceSquared(p.MapPosition, mapPosition))
            .ThenBy(p => p.Index)
            .FirstOrDefault();
    }

    public HuntSpawnPoint? FindNearestForWorld(int territoryId, uint mapId, Vector3 worldPosition,
        IDataManager? dataManager, string? rank = null)
    {
        var mapPosition = WorldToMap(dataManager, mapId, worldPosition);
        return mapPosition is { } map ? this.FindNearest(territoryId, map, rank) : null;
    }

    /// <summary>Convert game world X/Z to the map X/Y shown in the UI, using the supplied map sheet.</summary>
    public static Vector2? WorldToMap(IDataManager? dataManager, uint mapId, Vector3 worldPosition)
    {
        if (dataManager is null || mapId == 0) return null;
        try
        {
            var map = dataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRow(mapId);
            var point = Dalamud.Utility.MapUtil.WorldToMap(new Vector2(worldPosition.X, worldPosition.Z), map);
            return float.IsFinite(point.X) && float.IsFinite(point.Y) ? point : null;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>A player-recorded fixed waiting point, keyed by territory, rank and nearest spawn point.</summary>
public sealed class HuntWaitPoint
{
    public int TerritoryId { get; set; }
    public string SpawnRank { get; set; } = "S";
    public int SpawnIndex { get; set; }
    public float SpawnMapX { get; set; }
    public float SpawnMapY { get; set; }
    public float WorldX { get; set; }
    public float WorldY { get; set; }
    public float WorldZ { get; set; }
    public float MapX { get; set; }
    public float MapY { get; set; }
    public long RecordedAtUnixSeconds { get; set; }

    public Vector3 WorldPosition => new(this.WorldX, this.WorldY, this.WorldZ);
}

/// <summary>Records and looks up player-saved fixed S / SS waiting points.</summary>
public sealed class HuntWaitPointService
{
    public static readonly IReadOnlyList<string> FixedPointRanks = ["S", "SS"];

    public static bool IsFixedPointRank(string? rank) => rank is "S" or "SS";

    private readonly HuntSpawnPointLibrary library;
    private readonly Configuration config;
    private readonly IDataManager dataManager;
    private readonly IObjectTable objectTable;
    private readonly IClientState clientState;
    private readonly IPluginLog log;

    public HuntWaitPointService(HuntSpawnPointLibrary library, Configuration config, IDataManager dataManager,
        IObjectTable objectTable, IClientState clientState, IPluginLog log)
    {
        this.library = library;
        this.config = config;
        this.dataManager = dataManager;
        this.objectTable = objectTable;
        this.clientState = clientState;
        this.log = log;
    }

    public HuntSpawnPointLibrary Library => this.library;
    public int SavedCount => this.config.HuntNavexFixedPoints?.Count ?? 0;

    public HuntSpawnPoint? FindNearestToPlayer(string rank, out Vector2? playerMapPosition,
        out Vector3? playerWorldPosition)
    {
        playerMapPosition = null;
        playerWorldPosition = null;
        try
        {
            var player = this.objectTable.LocalPlayer;
            if (player is null || this.clientState.MapId == 0 || this.clientState.TerritoryType == 0) return null;
            var map = HuntSpawnPointLibrary.WorldToMap(this.dataManager, this.clientState.MapId, player.Position);
            if (map is null) return null;
            playerMapPosition = map;
            playerWorldPosition = player.Position;
            return this.library.FindNearest((int)this.clientState.TerritoryType, map.Value, rank);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 计算最近 S 刷新点失败");
            return null;
        }
    }

    public HuntWaitPoint? FindFixedPointForTarget(HuntTravelTarget target)
    {
        if (target.TerritoryTypeId == 0 || target.MapId == 0 || !target.HasWorldPosition) return null;
        var spawn = this.library.FindNearestForWorld((int)target.TerritoryTypeId, target.MapId,
            target.WorldPosition, this.dataManager, target.Rank);
        return spawn is null ? null : this.FindSaved(spawn.TerritoryId, spawn.Rank, spawn.Index);
    }

    public bool TryRecordCurrent(string rank, out string message)
    {
        message = string.Empty;
        var spawn = this.FindNearestToPlayer(rank, out var map, out var world);
        if (spawn is null || map is null || world is null)
        {
            message = $"当前位置附近没有 {RankLabel(rank)} 刷新点，或无法读取角色坐标。";
            return false;
        }

        var points = this.config.HuntNavexFixedPoints ??= [];
        points.RemoveAll(p => p.TerritoryId == spawn.TerritoryId &&
                              string.Equals(p.SpawnRank ?? "S", spawn.Rank, StringComparison.OrdinalIgnoreCase) &&
                              p.SpawnIndex == spawn.Index);
        points.Add(new HuntWaitPoint
        {
            TerritoryId = spawn.TerritoryId,
            SpawnRank = spawn.Rank,
            SpawnIndex = spawn.Index,
            SpawnMapX = spawn.MapPosition.X,
            SpawnMapY = spawn.MapPosition.Y,
            WorldX = world.Value.X,
            WorldY = world.Value.Y,
            WorldZ = world.Value.Z,
            MapX = map.Value.X,
            MapY = map.Value.Y,
            RecordedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        this.config.Save();
        message = $"已记录当前位置为 {spawn.TerritoryName} · {RankLabel(spawn.Rank)} 刷新点 #{spawn.Index + 1} 的固定等待点位。";
        this.log.Information("[我不是猎神] {Message}", message);
        return true;
    }

    /// <summary>
    /// One-click main/mini header action: pick the nearest alive S or SS sighting in the
    /// current territory and record the player's current position for its nearest spawn
    /// point. SSMinion / A / B do not use the spawn point library.
    /// </summary>
    public bool TryRecordNearby(IReadOnlyList<LiveSighting> sightings, int currentWorldId, out string message)
    {
        message = string.Empty;
        try
        {
            var player = this.objectTable.LocalPlayer;
            if (player is null)
            {
                message = "未登录或无法读取角色位置。";
                return false;
            }

            var territoryId = (int)this.clientState.TerritoryType;
            var candidates = sightings
                .Where(s => IsFixedPointRank(s.Rank) && s.WorldId == currentWorldId &&
                            s.TerritoryId == territoryId)
                .ToList();
            if (candidates.Count == 0)
            {
                message = "附近没有存活的 S / SS 目标，无法设置固定点位。";
                return false;
            }

            var position = player.Position;
            var target = candidates
                .Where(s => s.WorldX != 0f || s.WorldY != 0f || s.WorldZ != 0f)
                .OrderBy(s => Vector3.Distance(position, new Vector3(s.WorldX, s.WorldY, s.WorldZ)))
                .ThenByDescending(s => s.LastUpdatedMs)
                .FirstOrDefault() ?? candidates.OrderByDescending(s => s.LastUpdatedMs).First();
            if (!this.TryRecordCurrent(target.Rank, out message)) return false;
            return true;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 按附近 S/SS 目标录入固定点位失败");
            message = "读取当前位置失败，未设置固定点位。";
            return false;
        }
    }

    public bool TryClearCurrentNearest(string rank, out string message)
    {
        message = string.Empty;
        var spawn = this.FindNearestToPlayer(rank, out _, out _);
        if (spawn is null)
        {
            message = $"当前位置附近没有 {RankLabel(rank)} 刷新点。";
            return false;
        }

        var points = this.config.HuntNavexFixedPoints ??= [];
        var removed = points.RemoveAll(p => p.TerritoryId == spawn.TerritoryId &&
                                            string.Equals(p.SpawnRank ?? "S", spawn.Rank, StringComparison.OrdinalIgnoreCase) &&
                                            p.SpawnIndex == spawn.Index);
        if (removed == 0)
        {
            message = $"{spawn.TerritoryName} · {RankLabel(spawn.Rank)} 刷新点 #{spawn.Index + 1} 尚未设置固定点位。";
            return false;
        }
        this.config.Save();
        message = $"已清除 {spawn.TerritoryName} · {RankLabel(spawn.Rank)} 刷新点 #{spawn.Index + 1} 的固定等待点位。";
        return true;
    }

    public static string RankLabel(string rank) => rank == "SSMinion" ? "SS小怪" : rank;

    private HuntWaitPoint? FindSaved(int territoryId, string spawnRank, int spawnIndex) =>
        this.config.HuntNavexFixedPoints?.FirstOrDefault(p =>
            p.TerritoryId == territoryId && string.Equals(p.SpawnRank ?? "S", spawnRank, StringComparison.OrdinalIgnoreCase) &&
            p.SpawnIndex == spawnIndex);
}
