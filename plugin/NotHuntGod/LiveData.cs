using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dalamud.Plugin.Services;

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
    [JsonIgnore] public string SourceLabel => string.Equals(this.Source, "sonar", StringComparison.OrdinalIgnoreCase) ? "Sonar" : string.IsNullOrWhiteSpace(this.Source) ? "Garland Nest" : this.Source!;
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

/// <summary>
/// Polls the same public Garland Nest endpoint the site itself polls every
/// five seconds. No login, credentials or self-hosted relay are involved.
/// </summary>
public sealed class LiveHuntClient : IDisposable
{
    // The site switched to path-based snapshots. The legacy query endpoint now behaves like the
    // "S only" view; /snapshot/all carries every rank (A/B/S/SS/SSMinion) shown by the all-rank filter.
    public static readonly Uri SnapshotEndpoint = new("https://nest.garlandtools.cn/api/hunts/snapshot/all");
    public const string SsHistoryEndpointTemplate =
        "https://nest.garlandtools.cn/api/hunts/history?all_worlds=1&type=hunt&rank={0}&limit=8&offset=0";
    public const string KillHistoryEndpoint =
        "https://nest.garlandtools.cn/api/hunts/history?all_worlds=1&type=hunt&limit=200&offset=0";
    private static readonly JsonSerializerOptions HistoryJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly WorldCatalog worlds;
    private readonly IPluginLog log;
    private readonly HttpClient http;
    private readonly CancellationTokenSource cts = new();
    private readonly object gate = new();
    private LiveSnapshot? pending;
    private LiveFeedState state = LiveFeedState.Connecting;
    private string message = "正在连接实时数据…";
    private DateTimeOffset? lastSuccess;
    private long lastSnapshotNowMs;
    private int lastSightingCount;
    private DateTimeOffset nextDue = DateTimeOffset.MinValue;
    private DateTimeOffset nextSsHistoryDue = DateTimeOffset.MinValue;
    private DateTimeOffset nextKillHistoryDue = DateTimeOffset.MinValue;
    private bool refreshRequested;
    private bool ssHistoryRefreshRequested;
    private bool killHistoryRefreshRequested;
    private bool started;
    private bool disposed;
    private Task? runTask;
    private List<LiveSighting> ssHistory = [];
    private List<LiveSighting> pendingKills = [];
    private readonly HashSet<long> seenKilledObservationIds = [];
    private bool killHistorySeeded;

    public LiveHuntClient(WorldCatalog worlds, IPluginLog log)
    {
        this.worlds = worlds;
        this.log = log;
        this.http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15),
            DefaultRequestHeaders =
            {
                Accept = { new MediaTypeWithQualityHeaderValue("application/json") },
                UserAgent = { new ProductInfoHeaderValue("NotHuntGod", "0.1.19") },
            },
        };
    }

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(5);

    public void Start()
    {
        lock (this.gate)
        {
            if (this.started || this.disposed) return;
            this.started = true;
        }
        this.runTask = Task.Run(this.RunAsync);
    }

    public void RequestRefresh()
    {
        lock (this.gate)
        {
            this.refreshRequested = true;
            this.ssHistoryRefreshRequested = true;
            this.killHistoryRefreshRequested = true;
        }
    }

    public LiveSnapshot? TakePendingSnapshot()
    {
        lock (this.gate)
        {
            var value = this.pending;
            this.pending = null;
            return value;
        }
    }

    public LiveFeedStatus GetStatus()
    {
        lock (this.gate)
        {
            return new LiveFeedStatus(this.state, this.message, this.lastSuccess, this.lastSnapshotNowMs, this.lastSightingCount, SnapshotEndpoint.ToString());
        }
    }

    /// <summary>Latest finished SS / SSMinion observations from the same public platform.</summary>
    public List<LiveSighting> GetSsHistory()
    {
        lock (this.gate)
            return this.ssHistory.ToList();
    }

    /// <summary>Newly observed "killed" history rows since the previous all-rank history poll.</summary>
    public List<LiveSighting> TakePendingKills()
    {
        lock (this.gate)
        {
            var value = this.pendingKills;
            this.pendingKills = [];
            return value;
        }
    }

    private async Task RunAsync()
    {
        var token = this.cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var shouldFetch = false;
                var shouldFetchSsHistory = false;
                var shouldFetchKillHistory = false;
                lock (this.gate)
                {
                    if (this.refreshRequested || DateTimeOffset.UtcNow >= this.nextDue)
                    {
                        shouldFetch = true;
                        this.refreshRequested = false;
                        this.nextDue = DateTimeOffset.UtcNow + this.Interval;
                    }
                    if (this.ssHistoryRefreshRequested || DateTimeOffset.UtcNow >= this.nextSsHistoryDue)
                    {
                        shouldFetchSsHistory = true;
                        this.ssHistoryRefreshRequested = false;
                        this.nextSsHistoryDue = DateTimeOffset.UtcNow.AddSeconds(30);
                    }
                    if (this.killHistoryRefreshRequested || DateTimeOffset.UtcNow >= this.nextKillHistoryDue)
                    {
                        shouldFetchKillHistory = true;
                        this.killHistoryRefreshRequested = false;
                        this.nextKillHistoryDue = DateTimeOffset.UtcNow.AddSeconds(15);
                    }
                }

                if (shouldFetch)
                    await this.FetchOnceAsync(token);
                if (shouldFetchSsHistory)
                    await this.FetchSsHistoryAsync(token);
                if (shouldFetchKillHistory)
                    await this.FetchKillHistoryAsync(token);

                await Task.Delay(200, token);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
    }

    private async Task FetchOnceAsync(CancellationToken token)
    {
        try
        {
            var fetchedAt = DateTimeOffset.UtcNow;
            using var response = await this.http.GetAsync(SnapshotEndpoint, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(token);
            var snapshot = LiveSnapshotParser.Parse(json, this.worlds, fetchedAt);
            lock (this.gate)
            {
                this.pending = snapshot;
                this.state = LiveFeedState.Online;
                this.message = $"实时快照 · {snapshot.Sightings.Count} 条存活目击";
                this.lastSuccess = DateTimeOffset.Now;
                this.lastSnapshotNowMs = snapshot.ServerNow.ToUnixTimeMilliseconds();
                this.lastSightingCount = snapshot.Sightings.Count;
            }
            this.log.Debug("[我不是猎神] 已获取 Garland Nest 实时快照：{Count} 条存活目击", snapshot.Sightings.Count);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            lock (this.gate)
            {
                this.state = LiveFeedState.Error;
                this.message = "刷新失败：" + ShortError(ex);
            }
            this.log.Warning(ex, "[我不是猎神] 获取 Garland Nest 实时快照失败；保留上次数据，稍后重试");
        }
    }

    private async Task FetchSsHistoryAsync(CancellationToken token)
    {
        try
        {
            var history = new List<LiveSighting>();
            foreach (var rank in new[] { "SS", "SSMinion" })
            {
                var url = string.Format(SsHistoryEndpointTemplate, rank);
                using var response = await this.http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(token);
                var envelope = JsonSerializer.Deserialize<LiveHistoryEnvelope>(json, HistoryJsonOptions) ?? new LiveHistoryEnvelope();
                foreach (var row in envelope.Results)
                {
                    if (!string.Equals(row.Rank, rank, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!this.worlds.TryGet(row.WorldId, out var world)) continue;
                    row.World = world;
                    history.Add(row);
                }
            }

            lock (this.gate)
                this.ssHistory = history.OrderByDescending(s => s.LastUpdatedMs).ToList();
            this.log.Debug("[我不是猎神] 已获取 SS / SS 小怪最近记录：{Count} 条", history.Count);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 获取 SS / SS 小怪最近记录失败；保留上一批记录");
        }
    }

    private async Task FetchKillHistoryAsync(CancellationToken token)
    {
        try
        {
            using var response = await this.http.GetAsync(KillHistoryEndpoint, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(token);
            var envelope = JsonSerializer.Deserialize<LiveHistoryEnvelope>(json, HistoryJsonOptions) ?? new LiveHistoryEnvelope();
            var newKills = new List<LiveSighting>();
            lock (this.gate)
            {
                if (!this.killHistorySeeded)
                {
                    foreach (var row in envelope.Results)
                    {
                        if (string.Equals(row.EndedReason, "killed", StringComparison.OrdinalIgnoreCase) && row.ObservationId > 0)
                            this.seenKilledObservationIds.Add(row.ObservationId);
                    }
                    this.killHistorySeeded = true;
                    this.log.Debug("[我不是猎神] 击杀历史基线已建立：{Count} 条在历史结果中", envelope.Results.Count);
                }
                else
                {
                    foreach (var row in envelope.Results)
                    {
                        if (!string.Equals(row.EndedReason, "killed", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!LiveSnapshotParser.IsTrackedRank(row.Rank)) continue;
                        if (!this.worlds.TryGet(row.WorldId, out var world)) continue;
                        if (row.ObservationId <= 0 || !this.seenKilledObservationIds.Add(row.ObservationId)) continue;
                        row.World = world;
                        newKills.Add(row);
                    }

                    if (newKills.Count > 0)
                    {
                        this.pendingKills.AddRange(newKills);
                        this.log.Debug("[我不是猎神] 击杀历史新增 {Count} 条：{Names}",
                            newKills.Count, string.Join("、", newKills.Take(5).Select(s => s.Name)));
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 获取击杀历史失败；下一轮重试");
        }
    }

    private static string ShortError(Exception ex)
    {
        var text = ex.Message;
        if (ex is HttpRequestException && text.Length > 140) text = text[..140];
        return text;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.disposed) return;
            this.disposed = true;
        }
        this.cts.Cancel();
        var task = this.runTask;
        if (task is not null)
        {
            _ = task.ContinueWith(_ =>
            {
                this.http.Dispose();
                this.cts.Dispose();
            }, TaskScheduler.Default);
        }
        else
        {
            this.http.Dispose();
            this.cts.Dispose();
        }
    }
}
