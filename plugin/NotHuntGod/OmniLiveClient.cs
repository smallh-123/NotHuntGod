using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Dalamud.Utility;

namespace NotHuntGod;

/// <summary>
/// Hunt data source backed by OmniToolbox's documented in-process HuntShare IPC.
/// No web/API request is made by this class. The event stream wakes it up for
/// changes and a local IPC snapshot is also read periodically as a fallback.
/// </summary>
public sealed class LiveHuntClient : IDisposable
{
    public const string SourceName = "OmniToolbox.Hunt IPC";
    public const string SubscriberId = "NotHuntGod";
    public const string GetSnapshotIpc = "OmniToolbox.Hunt.GetSnapshot";
    public const string UpdatedIpc = "OmniToolbox.Hunt.Updated";
    public const string EventIpc = "OmniToolbox.Hunt.Event";
    public const string SubscribeStreamIpc = "OmniToolbox.Hunt.SubscribeStream";
    public const string UnsubscribeStreamIpc = "OmniToolbox.Hunt.UnsubscribeStream";
    public const string RequestRefreshIpc = "OmniToolbox.Hunt.RequestRefresh";
    public const int DefaultResyncSeconds = 10;

    private readonly WorldCatalog worlds;
    private readonly MobCatalog mobs;
    private readonly IDataManager dataManager;
    private readonly IPluginLog log;
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly CancellationTokenSource cts = new();
    private readonly object gate = new();
    private readonly ICallGateSubscriber<Task<string>> getSnapshot;
    private readonly ICallGateSubscriber<string, object> updated;
    private readonly ICallGateSubscriber<string, object> huntEvent;
    private readonly ICallGateSubscriber<string, bool, Task<string>> subscribeStream;
    private readonly ICallGateSubscriber<string, Task<string>> unsubscribeStream;
    private readonly ICallGateSubscriber<bool, Task<string>> requestRefresh;
    private readonly Action<string> updatedCallback;
    private readonly Action<string> huntEventCallback;
    private readonly HashSet<(long Revision, long Seq)> seenKillEvents = [];

    private LiveSnapshot? pending;
    private LiveFeedState state = LiveFeedState.Connecting;
    private string message = "正在连接 Omni 狩猎播报 IPC…";
    private DateTimeOffset? lastSuccess;
    private long lastSnapshotNowMs;
    private int lastSightingCount;
    private List<LiveSighting> ssHistory = [];
    private List<LiveSighting> pendingKills = [];
    private DateTimeOffset nextLocalResyncAt = DateTimeOffset.MinValue;
    private DateTimeOffset nextStreamTryAt = DateTimeOffset.MinValue;
    private int dirty = 1;
    private int forceRequested;
    private bool eventsSubscribed;
    private bool streamSubscribed;
    private bool started;
    private bool disposed;
    private Task? runTask;
    private int lastTransportErrorStamp;

    public LiveHuntClient(WorldCatalog worlds, MobCatalog mobs, IDalamudPluginInterface pluginInterface,
        IDataManager dataManager, IPluginLog log)
    {
        this.worlds = worlds;
        this.mobs = mobs;
        this.pluginInterface = pluginInterface;
        this.dataManager = dataManager;
        this.log = log;
        this.getSnapshot = pluginInterface.GetIpcSubscriber<Task<string>>(GetSnapshotIpc);
        this.updated = pluginInterface.GetIpcSubscriber<string, object>(UpdatedIpc);
        this.huntEvent = pluginInterface.GetIpcSubscriber<string, object>(EventIpc);
        this.subscribeStream = pluginInterface.GetIpcSubscriber<string, bool, Task<string>>(SubscribeStreamIpc);
        this.unsubscribeStream = pluginInterface.GetIpcSubscriber<string, Task<string>>(UnsubscribeStreamIpc);
        this.requestRefresh = pluginInterface.GetIpcSubscriber<bool, Task<string>>(RequestRefreshIpc);
        this.updatedCallback = this.HandleUpdated;
        this.huntEventCallback = this.HandleHuntEvent;
    }

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(DefaultResyncSeconds);

    public void Start()
    {
        lock (this.gate)
        {
            if (this.started || this.disposed) return;
            this.started = true;
        }
        this.runTask = Task.Run(() => this.RunAsync(this.cts.Token));
    }

    public void RequestRefresh()
    {
        Interlocked.Exchange(ref this.forceRequested, 1);
        Interlocked.Exchange(ref this.dirty, 1);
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
            return new LiveFeedStatus(this.state, this.message, this.lastSuccess, this.lastSnapshotNowMs,
                this.lastSightingCount, SourceName);
        }
    }

    public List<LiveSighting> GetSsHistory()
    {
        lock (this.gate)
            return this.ssHistory.ToList();
    }

    public List<LiveSighting> TakePendingKills()
    {
        lock (this.gate)
        {
            var value = this.pendingKills;
            this.pendingKills = [];
            return value;
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await this.PollOnceAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this.SetTransportError(ex);
                    await Task.Delay(1000, token).ConfigureAwait(false);
                }
                await Task.Delay(250, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
        finally
        {
            await this.TeardownAsync().ConfigureAwait(false);
        }
    }

    private async Task PollOnceAsync(CancellationToken token)
    {
        if (!this.getSnapshot.HasFunction)
        {
            this.SetWaiting("等待 Omni Toolbox 狩猎播报 IPC…");
            return;
        }

        if (!this.eventsSubscribed)
            this.SubscribeEvents();

        var now = DateTimeOffset.UtcNow;
        if (!this.streamSubscribed && now >= this.nextStreamTryAt)
        {
            this.nextStreamTryAt = now.AddSeconds(5);
            await this.TrySubscribeStreamAsync(token).ConfigureAwait(false);
        }

        var force = Interlocked.Exchange(ref this.forceRequested, 0) == 1;
        if (force)
            await this.TryRequestRefreshAsync(token).ConfigureAwait(false);

        var changed = Interlocked.Exchange(ref this.dirty, 0) == 1;
        if (changed || force || now >= this.nextLocalResyncAt)
            await this.FetchSnapshotAsync(token).ConfigureAwait(false);
    }

    private void SubscribeEvents()
    {
        try
        {
            if (!this.updated.HasFunction || !this.huntEvent.HasFunction) return;
            this.updated.Subscribe(this.updatedCallback);
            this.huntEvent.Subscribe(this.huntEventCallback);
            this.eventsSubscribed = true;
            this.log.Debug("[我不是猎神] 已订阅 Omni 狩猎播报更新事件");
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 订阅 Omni 狩猎播报事件失败，稍后重试");
        }
    }

    private async Task TrySubscribeStreamAsync(CancellationToken token)
    {
        if (!this.subscribeStream.HasFunction) return;
        try
        {
            var json = await this.subscribeStream.InvokeFunc(SubscriberId, true).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("accepted", out var accepted) &&
                accepted.ValueKind == JsonValueKind.True)
            {
                this.streamSubscribed = true;
                Interlocked.Exchange(ref this.dirty, 1);
                this.log.Debug("[我不是猎神] 已向 OmniToolbox 订阅狩猎实时流");
            }
            else if (document.RootElement.TryGetProperty("error", out var error))
            {
                this.log.Debug("[我不是猎神] OmniToolbox 狩猎实时流订阅被拒绝：{Error}", error.ToString());
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            this.log.Debug(ex, "[我不是猎神] 订阅 OmniToolbox 狩猎实时流失败");
        }
    }

    private async Task TryRequestRefreshAsync(CancellationToken token)
    {
        if (!this.requestRefresh.HasFunction) return;
        try
        {
            await this.requestRefresh.InvokeFunc(true).ConfigureAwait(false);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            this.log.Debug(ex, "[我不是猎神] 请求 OmniToolbox 刷新狩猎快照失败");
        }
    }

    private async Task FetchSnapshotAsync(CancellationToken token)
    {
        var json = await this.getSnapshot.InvokeFunc().ConfigureAwait(false);
        var payload = OmniHuntJson.ParseSnapshot(json);
        if (!payload.Available)
        {
            this.SetWaiting(string.IsNullOrWhiteSpace(payload.Error)
                ? "Omni 狩猎播报暂不可用，等待恢复…"
                : "Omni 狩猎播报暂不可用：" + payload.Error);
            return;
        }

        var fetchedAt = DateTimeOffset.UtcNow;
        var serverTime = payload.ServerTime > 0
            ? DateTimeOffset.FromUnixTimeSeconds(payload.ServerTime)
            : fetchedAt;
        var sightings = new List<LiveSighting>();
        var recentSs = new List<LiveSighting>();
        var missingKillExpired = 0;
        foreach (var record in payload.Records)
        {
            var sighting = OmniHuntMapping.ToLiveSighting(record, this.worlds, this.mobs,
                this.WorldToMap, payload.ServerTime);
            if (sighting is null) continue;
            if (sighting.IsFinished)
            {
                if (sighting.Rank is "SS" or "SSMinion") recentSs.Add(sighting);
            }
            else
            {
                if (OmniHuntPolicy.IsMissingKillExpired(sighting, fetchedAt))
                {
                    missingKillExpired++;
                    continue;
                }
                sightings.Add(sighting);
            }
        }

        lock (this.gate)
        {
            this.pending = new LiveSnapshot(fetchedAt, serverTime, sightings);
            this.ssHistory = recentSs.OrderByDescending(s => s.LastUpdatedMs).ToList();
            this.state = LiveFeedState.Online;
            this.message = $"Omni 狩猎播报 · {sightings.Count} 条存活目击";
            this.lastSuccess = DateTimeOffset.Now;
            this.lastSnapshotNowMs = serverTime.ToUnixTimeMilliseconds();
            this.lastSightingCount = sightings.Count;
            this.nextLocalResyncAt = DateTimeOffset.UtcNow + this.Interval;
        }
        this.log.Debug("[我不是猎神] 已读取 OmniToolbox 狩猎快照：{Count} 条存活目击，revision {Revision}",
            sightings.Count, payload.Revision);
        if (missingKillExpired > 0)
            this.log.Debug("[我不是猎神] 已从实时列表清除 {Count} 条超过 30 分钟未收到击杀信息的目击", missingKillExpired);
    }

    private Vector2? WorldToMap(uint mapId, Vector3 position)
    {
        if (mapId != 0)
        {
            try
            {
                var map = this.dataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRow(mapId);
                var converted = MapUtil.WorldToMap(new Vector2(position.X, position.Z), map);
                if (float.IsFinite(converted.X) && float.IsFinite(converted.Y))
                    return converted;
            }
            catch (Exception ex)
            {
                this.log.Debug(ex, "[我不是猎神] Omni 坐标转为地图坐标失败，使用回退换算（map {MapId}）", mapId);
            }
        }

        return new Vector2(position.X * 0.02f + 21.5f, position.Z * 0.02f + 21.5f);
    }

    private void HandleUpdated(string json)
    {
        Interlocked.Exchange(ref this.dirty, 1);
    }

    private void HandleHuntEvent(string json)
    {
        try
        {
            var payload = OmniHuntJson.ParseEvent(json);
            if (string.Equals(payload.EventKind, "killed", StringComparison.OrdinalIgnoreCase))
            {
                var sighting = OmniHuntMapping.ToLiveSighting(payload.Record, this.worlds, this.mobs,
                    this.WorldToMap, 0);
                if (sighting is not null)
                {
                    lock (this.gate)
                    {
                        if (payload.Revision > 0 && payload.Seq > 0)
                        {
                            if (!this.seenKillEvents.Add((payload.Revision, payload.Seq))) return;
                        }
                        this.pendingKills.Add(sighting);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 解析 Omni 狩猎播报事件失败");
        }
        Interlocked.Exchange(ref this.dirty, 1);
    }

    private void SetWaiting(string text)
    {
        lock (this.gate)
        {
            this.state = LiveFeedState.Connecting;
            this.message = text;
        }
    }

    private void SetTransportError(Exception ex)
    {
        var stamp = Environment.TickCount;
        var shouldLog = Math.Abs(stamp - this.lastTransportErrorStamp) > 30000 ||
                        this.lastTransportErrorStamp == 0;
        this.lastTransportErrorStamp = stamp;
        lock (this.gate)
        {
            this.state = LiveFeedState.Error;
            this.message = "Omni IPC 读取失败：" + ShortError(ex);
        }
        if (shouldLog)
            this.log.Warning(ex, "[我不是猎神] 读取 Omni 狩猎播报 IPC 失败；保留上次数据");
    }

    private static string ShortError(Exception ex)
    {
        var text = ex.Message;
        return text.Length > 140 ? text[..140] : text;
    }

    private async Task TeardownAsync()
    {
        if (this.eventsSubscribed)
        {
            try { this.updated.Unsubscribe(this.updatedCallback); } catch { }
            try { this.huntEvent.Unsubscribe(this.huntEventCallback); } catch { }
            this.eventsSubscribed = false;
        }

        if (this.streamSubscribed)
        {
            try
            {
                if (this.unsubscribeStream.HasFunction)
                {
                    var task = this.unsubscribeStream.InvokeFunc(SubscriberId);
                    await Task.WhenAny(task, Task.Delay(1000)).ConfigureAwait(false);
                }
            }
            catch
            {
                // host may already be unloading
            }
            this.streamSubscribed = false;
        }
    }

    public void Dispose()
    {
        Task? task;
        lock (this.gate)
        {
            if (this.disposed) return;
            this.disposed = true;
            task = this.runTask;
        }
        this.cts.Cancel();
        if (task is not null)
        {
            try { task.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }
        this.cts.Dispose();
    }
}
