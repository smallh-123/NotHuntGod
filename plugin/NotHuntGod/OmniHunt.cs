using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace NotHuntGod;

public sealed class OmniHuntRecord
{
    public long Seq { get; init; }
    public long Revision { get; init; }
    public string EventKind { get; init; } = string.Empty;
    public uint WorldId { get; init; }
    public uint TerritoryId { get; init; }
    public uint InstanceId { get; init; }
    public uint NameId { get; init; }
    public int Rank { get; init; }
    public string MarkKind { get; init; } = string.Empty;
    public string Phase { get; init; } = string.Empty;
    public uint? ActorId { get; init; }
    public float? PosX { get; init; }
    public float? PosY { get; init; }
    public float? PosZ { get; init; }
    public uint? CurrentHp { get; init; }
    public uint? MaxHp { get; init; }
    public int NearbyPlayers { get; init; }
    public long? FirstSeenAt { get; init; }
    public long? LastSeenAt { get; init; }
    public long? KilledAt { get; init; }
    public uint? LastDeadActorId { get; init; }
    public long? WindowOpenAt { get; init; }
    public long? WindowCloseAt { get; init; }
    public long? LastWindowSweepAt { get; init; }
    public long UpdatedAt { get; init; }
}

public sealed class OmniHuntSnapshotPayload
{
    public int ApiVersion { get; init; }
    public long Revision { get; init; }
    public long ServerTime { get; init; }
    public bool Available { get; init; } = true;
    public string? Error { get; init; }
    public List<OmniHuntRecord> Records { get; init; } = [];
}

public sealed class OmniHuntEventPayload
{
    public int ApiVersion { get; init; }
    public long Seq { get; init; }
    public long Revision { get; init; }
    public string EventKind { get; init; } = string.Empty;
    public OmniHuntRecord Record { get; init; } = new();
}

/// <summary>
/// Parser for the JSON returned by OmniToolbox's documented Hunt IPC
/// (IPC/狩猎.md, apiVersion 1). The docs use camelCase field names while the
/// public record attributes use snake_case, so every lookup accepts both.
/// </summary>
public static class OmniHuntJson
{
    public static OmniHuntSnapshotPayload ParseSnapshot(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("Omni Hunt snapshot is not a JSON object");

        var records = new List<OmniHuntRecord>();
        if (TryGet(root, "records", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object) records.Add(ParseRecord(item));
        }

        return new OmniHuntSnapshotPayload
        {
            ApiVersion = (int)(ReadLong(root, "apiVersion") ?? 1),
            Revision = ReadLong(root, "revision") ?? 0,
            ServerTime = ReadLong(root, "serverTime") ?? 0,
            Available = ReadBool(root, "available") ?? true,
            Error = ReadString(root, "error"),
            Records = records,
        };
    }

    public static OmniHuntEventPayload ParseEvent(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("Omni Hunt event is not a JSON object");

        var record = ParseRecord(root);
        return new OmniHuntEventPayload
        {
            ApiVersion = (int)(ReadLong(root, "apiVersion") ?? 1),
            Seq = ReadLong(root, "seq") ?? 0,
            Revision = ReadLong(root, "revision") ?? 0,
            EventKind = (ReadString(root, "eventKind") ?? string.Empty).Trim().ToLowerInvariant(),
            Record = record,
        };
    }

    private static OmniHuntRecord ParseRecord(JsonElement root)
    {
        return new OmniHuntRecord
        {
            Seq = ReadLong(root, "seq") ?? 0,
            Revision = ReadLong(root, "revision") ?? 0,
            EventKind = (ReadString(root, "eventKind") ?? string.Empty).Trim().ToLowerInvariant(),
            WorldId = (uint)Math.Max(0, ReadLong(root, "worldID") ?? 0),
            TerritoryId = (uint)Math.Max(0, ReadLong(root, "territoryID") ?? 0),
            InstanceId = (uint)Math.Max(0, ReadLong(root, "instanceID") ?? 0),
            NameId = (uint)Math.Max(0, ReadLong(root, "nameID") ?? 0),
            Rank = (int)(ReadLong(root, "rank") ?? 0),
            MarkKind = ReadString(root, "markKind") ?? string.Empty,
            Phase = ReadString(root, "phase") ?? string.Empty,
            ActorId = ReadUInt(root, "actorID"),
            PosX = ReadFloat(root, "posX"),
            PosY = ReadFloat(root, "posY"),
            PosZ = ReadFloat(root, "posZ"),
            CurrentHp = ReadUInt(root, "currentHP"),
            MaxHp = ReadUInt(root, "maxHP"),
            NearbyPlayers = (int)(ReadLong(root, "nearbyPlayers") ?? 0),
            FirstSeenAt = ReadLong(root, "firstSeenAt"),
            LastSeenAt = ReadLong(root, "lastSeenAt"),
            KilledAt = ReadLong(root, "killedAt"),
            LastDeadActorId = ReadUInt(root, "lastDeadActorID"),
            WindowOpenAt = ReadLong(root, "windowOpenAt"),
            WindowCloseAt = ReadLong(root, "windowCloseAt"),
            LastWindowSweepAt = ReadLong(root, "lastWindowSweepAt"),
            UpdatedAt = ReadLong(root, "updatedAt") ?? 0,
        };
    }

    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out value)) return true;
        if (obj.ValueKind == JsonValueKind.Object)
        {
            var normalized = name.Replace("_", string.Empty);
            foreach (var property in obj.EnumerateObject())
            {
                if (string.Equals(property.Name.Replace("_", string.Empty), normalized,
                        StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string? ReadString(JsonElement obj, string name)
    {
        if (!TryGet(obj, name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        return value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : value.ToString();
    }

    private static long? ReadLong(JsonElement obj, string name)
    {
        if (!TryGet(obj, name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out var number)) return number;
            if (value.TryGetDouble(out var doubleNumber) && double.IsFinite(doubleNumber)) return (long)doubleNumber;
        }
        if (value.ValueKind == JsonValueKind.String &&
            long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }

    private static uint? ReadUInt(JsonElement obj, string name)
    {
        var value = ReadLong(obj, name);
        return value is > 0 and <= uint.MaxValue ? (uint)value.Value : value == 0 ? 0u : null;
    }

    private static float? ReadFloat(JsonElement obj, string name)
    {
        if (!TryGet(obj, name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Number) return null;
        return value.TryGetSingle(out var number) && float.IsFinite(number) ? number : null;
    }

    private static bool? ReadBool(JsonElement obj, string name)
    {
        if (!TryGet(obj, name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }
}

public static class OmniHuntMapping
{
    public static LiveSighting? ToLiveSighting(OmniHuntRecord record, WorldCatalog worlds, MobCatalog mobs,
        Func<uint, Vector3, Vector2?> worldToMap, long serverTime)
    {
        if (record.WorldId == 0 || record.TerritoryId == 0 || record.NameId == 0) return null;
        if (!worlds.TryGet((int)record.WorldId, out var world)) return null;
        var rank = RankFromMarkKind(record);
        if (rank is null) return null;

        var mob = mobs.TryGet((int)record.NameId, out var info) ? info : null;
        var alive = string.Equals(record.Phase, "Alive", StringComparison.OrdinalIgnoreCase);
        var firstSeen = FirstPositive(record.FirstSeenAt, record.LastSeenAt, record.UpdatedAt, serverTime);
        var lastSeen = alive
            ? FirstPositive(record.LastSeenAt, record.UpdatedAt, serverTime)
            : FirstPositive(record.KilledAt, record.LastSeenAt, record.UpdatedAt, serverTime);

        var x = 0f;
        var y = 0f;
        if (record.PosX is { } px && record.PosZ is { } pz && float.IsFinite(px) && float.IsFinite(pz))
        {
            var mapPosition = worldToMap(mob is not null ? (uint)mob.MapId : 0u,
                new Vector3(px, record.PosY ?? 0f, pz));
            if (mapPosition is { } map)
            {
                x = map.X;
                y = map.Y;
            }
        }

        var health = 0;
        if (alive && record.CurrentHp is { } hp && record.MaxHp is > 0)
            health = Math.Clamp((int)Math.Ceiling(hp * 100d / record.MaxHp.Value), 0, 100);
        else if (alive)
            health = 100;

        return new LiveSighting
        {
            Id = $"{record.WorldId}:{record.TerritoryId}:{record.InstanceId}:{record.NameId}",
            RawId = (int)record.NameId,
            Type = "hunt",
            Name = mob?.Name ?? ("#" + record.NameId.ToString(CultureInfo.InvariantCulture)),
            WorldId = (int)record.WorldId,
            WorldName = world.Name,
            TerritoryId = (int)record.TerritoryId,
            TerritoryName = mob?.TerritoryName ?? string.Empty,
            Instance = record.InstanceId > 0 ? record.InstanceId.ToString(CultureInfo.InvariantCulture) : string.Empty,
            X = x,
            Y = y,
            WorldX = record.PosX ?? 0f,
            WorldY = record.PosY ?? 0f,
            WorldZ = record.PosZ ?? 0f,
            Progress = health,
            LastUpdatedMs = lastSeen * 1000L,
            FirstSeenAtMs = firstSeen * 1000L,
            IsFinished = !alive,
            Source = "omni",
            Rank = rank,
            ObservationId = record.Seq > 0 ? record.Seq : 0,
            EndedAtMs = record.KilledAt is > 0 || !alive ? lastSeen * 1000L : null,
            EndedReason = record.KilledAt is > 0 ? "killed" : null,
            World = world,
        };
    }

    public static string? RankFromMarkKind(OmniHuntRecord record)
    {
        var kind = record.MarkKind.Trim().ToLowerInvariant().Replace(" ", string.Empty).Replace("-", "_");
        return kind switch
        {
            "s" => "S",
            "a" => "A",
            "b" => "B",
            "ss" => "SS",
            "ss_minion" or "ssminion" or "ss_minions" => "SSMinion",
            _ => record.Rank switch
            {
                2 => "A",
                3 => "S",
                1 => "SSMinion",
                _ => null,
            },
        };
    }

    private static long FirstPositive(params long?[] values)
    {
        foreach (var value in values)
            if (value is > 0) return value.Value;
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}

public static class OmniHuntPolicy
{
    /// <summary>Alive entries with no kill report for this long are removed from the live list.</summary>
    public const int MissingKillRemovalSeconds = 30 * 60;

    public static bool IsMissingKillExpired(LiveSighting sighting, DateTimeOffset now)
    {
        if (sighting.IsFinished || sighting.FirstSeenAtMs <= 0) return false;
        return now.ToUnixTimeMilliseconds() - sighting.FirstSeenAtMs >= MissingKillRemovalSeconds * 1000L;
    }
}
