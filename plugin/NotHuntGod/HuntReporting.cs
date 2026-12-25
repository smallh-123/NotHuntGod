using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using MQTTnet;
using MQTTnet.Client;

namespace NotHuntGod;

/// <summary>
/// The signing primitive bundled with SilverDasher (银山雀儿). The upstream native
/// DLL's DllMain fails to initialize on this host, so the bundled copy has a tiny
/// entry-point bypass; its exported functions themselves are unchanged.
/// </summary>
internal static class SilverDasherWeaver
{
    private static readonly object Gate = new();
    private static string? libraryPath;
    private static bool resolverInstalled;

    [DllImport("SilverDasher.Weaver.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "Judge")]
    private static extern IntPtr NativeJudge();

    [DllImport("SilverDasher.Weaver.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "Weave")]
    private static extern IntPtr NativeWeave(ref byte a, ref byte b);

    [DllImport("SilverDasher.Weaver.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "Seal")]
    private static extern IntPtr NativeSeal(ref byte a, ref byte b);

    public static void Initialize(string pluginDirectory)
    {
        lock (Gate)
        {
            if (resolverInstalled) return;
            libraryPath = Path.Combine(pluginDirectory, "SilverDasher.Weaver.dll");
            NativeLibrary.SetDllImportResolver(typeof(SilverDasherWeaver).Assembly, Resolve);
            resolverInstalled = true;
        }
    }

    private static IntPtr Resolve(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName.Equals("SilverDasher.Weaver.dll", StringComparison.OrdinalIgnoreCase) && libraryPath is not null)
            return NativeLibrary.Load(libraryPath);
        return IntPtr.Zero;
    }

    public static string Judge() => Read(NativeJudge(), 32);

    public static string Weave(string content, string session)
    {
        var inputBytes = Encoding.UTF8.GetByteCount(content);
        return Transform(NativeWeave, content, session, 4 * ((inputBytes + 2) / 3));
    }

    public static string Seal(string first, string second) => Transform(NativeSeal, first, second, 44);

    private delegate IntPtr TransformNative(ref byte a, ref byte b);

    private static string Transform(TransformNative function, string first, string second, int resultLength)
    {
        // SilverDasher's managed wrapper lets the strings run to a zero byte after a
        // UTF-8 byte array. Keep a real terminator ourselves so the native side never
        // reads past the managed buffer.
        var a = Encoding.UTF8.GetBytes(first + "\0");
        var b = Encoding.UTF8.GetBytes(second + "\0");
        return Read(function(ref a[0], ref b[0]), resultLength);
    }

    private static string Read(IntPtr pointer, int length)
    {
        if (pointer == IntPtr.Zero) return string.Empty;
        // The CRT init is bypassed, so the native allocator's terminator is not
        // reliable after the returned base64 text. The exported formats have fixed
        // lengths: Judge = 32 hex, Seal = base64(SHA-256) = 44, Weave = base64(input).
        return Marshal.PtrToStringAnsi(pointer, length)?.Trim() ?? string.Empty;
    }
}

public static class HuntReportProtocol
{
    // SilverDasher.Core.dll assembly version 0.7.0.1, packed the same way as
    // SilverDasher's DataStorage.Version.
    public const int WireVersion = 0x00070001;

    public static string BuildHuntMessage(int mobId, int healthPercent, uint territory, uint instance, uint world,
        int x, int y, uint actor, long unixSeconds)
    {
        var payload = new Dictionary<string, object?>
        {
            ["t"] = "hunt",
            ["v"] = WireVersion,
            ["id"] = mobId,
            ["i"] = instance,
            ["w"] = world,
            ["ts"] = unixSeconds.ToString(CultureInfo.InvariantCulture),
            ["m"] = territory,
            ["c"] = new Dictionary<string, int> { ["x"] = x, ["y"] = y },
        };
        if (actor != 0) payload["a"] = actor;
        payload["hp"] = healthPercent;
        return JsonSerializer.Serialize(payload);
    }

    public static string BuildMobDeathMessage(int mobId, uint territory, uint world, uint instance, uint visit,
        uint actor, long observedAtMilliseconds)
    {
        var payload = new Dictionary<string, object?>
        {
            ["t"] = "die",
            ["v"] = WireVersion,
            ["m"] = territory,
            ["id"] = mobId,
            ["a"] = actor,
            ["at"] = observedAtMilliseconds,
        };
        if (visit != 0) payload["vis"] = visit;
        else payload["w"] = world;
        if (instance != 0) payload["i"] = instance;
        return JsonSerializer.Serialize(payload);
    }
}

/// <summary>
/// Native hunt report sender ported from SilverDasher 0.7.0.1's network module:
/// /wake authentication, encrypted MQTT upload to tree.garlandtools.cn, periodic
/// hunt HP snapshots, hunt deaths, and trigger-mob death reports.
/// </summary>
public sealed class HuntReportService : IDisposable
{
    private const string NestBase = "https://nest.garlandtools.cn/";
    private const string WakeEndpoint = NestBase + "wake";
    private const string PluginSettingsEndpoint = NestBase + "api/hunts/plugin-settings";
    private const string TriggerPolicyEndpoint = NestBase + "api/hunts/trigger-mobs";
    private const string TreeEndpoint = "wss://tree.garlandtools.cn:8084/mqtt";
    private const int DefaultReportSeconds = 6;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly TimeSpan PolicyLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PolicyRetryInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RearmDelay = TimeSpan.FromSeconds(15);

    private readonly Configuration config;
    private readonly IObjectTable objectTable;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly MobCatalog mobs;
    private readonly IPluginLog log;
    private readonly ConcurrentQueue<string> outbox = new();
    private readonly Dictionary<string, TrackedMob> currentMobs = new();
    private readonly Dictionary<uint, DateTime> deadTriggerMobs = new();
    private readonly object workerGate = new();

    private CancellationTokenSource? workerCts;
    private Task? workerTask;
    private string identity = string.Empty;
    private DateTime nextScanAt = DateTime.MinValue;
    private DateTime nextPolicyFetchAt = DateTime.MinValue;
    private int policyFetchInFlight;
    private volatile Dictionary<uint, HashSet<int>> triggerPolicy = new();
    private volatile string status = "未开启";
    private volatile bool connected;
    private int sentCount;
    private long lastSentAtTicks;
    private int reportIntervalSeconds = DefaultReportSeconds;
    private uint lastTerritory;
    private uint lastInstance;
    private bool disposed;

    public HuntReportService(Configuration config, IObjectTable objectTable, IClientState clientState,
        IPlayerState playerState, MobCatalog mobs, IPluginLog log, string pluginDirectory)
    {
        this.config = config;
        this.objectTable = objectTable;
        this.clientState = clientState;
        this.playerState = playerState;
        this.mobs = mobs;
        this.log = log;
        SilverDasherWeaver.Initialize(pluginDirectory);
    }

    public bool Enabled => this.config.HuntReportingEnabled;

    public bool IsConnected => this.connected;

    public string Status => this.status;

    public int SentCount => Volatile.Read(ref this.sentCount);

    public DateTime? LastSentAt
    {
        get
        {
            var ticks = Interlocked.Read(ref this.lastSentAtTicks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
        }
    }

    public void Update()
    {
        if (this.disposed) return;
        if (!this.config.HuntReportingEnabled)
        {
            this.StopWorker("未开启");
            return;
        }

        if (!this.clientState.IsLoggedIn || !this.playerState.IsLoaded)
        {
            this.StopWorker("等待角色登录");
            return;
        }

        try
        {
            var name = this.playerState.CharacterName;
            var homeWorld = this.playerState.HomeWorld.Value;
            var homeName = homeWorld.Name.ToString();
            var homeId = homeWorld.RowId;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(homeName) || homeId == 0)
                return;
            var nextIdentity = name + "|" + homeId;
            if (this.workerCts is null || !string.Equals(this.identity, nextIdentity, StringComparison.Ordinal))
            {
                this.StopWorker("正在连接");
                this.identity = nextIdentity;
                this.ResetScanState();
                var cts = new CancellationTokenSource();
                this.workerCts = cts;
                Interlocked.Exchange(ref this.sentCount, 0);
                Interlocked.Exchange(ref this.lastSentAtTicks, 0);
                this.status = "正在验证银山雀身份…";
                this.workerTask = Task.Run(() => this.WorkerLoopAsync(name, homeName, homeId, cts.Token));
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 银山雀上报读取角色信息失败");
            return;
        }

        var now = DateTime.UtcNow;
        if (now >= this.nextPolicyFetchAt && Interlocked.CompareExchange(ref this.policyFetchInFlight, 1, 0) == 0)
        {
            this.nextPolicyFetchAt = now.AddMinutes(5);
            _ = this.RefreshTriggerPolicyAsync();
        }

        if (this.connected && now >= this.nextScanAt)
        {
            this.nextScanAt = now.AddSeconds(Math.Clamp(this.reportIntervalSeconds, DefaultReportSeconds, 60));
            try
            {
                this.ScanOnce(now);
            }
            catch (Exception ex)
            {
                this.log.Debug(ex, "[我不是猎神] 银山雀上报扫描附近怪物失败");
            }
        }
    }

    private async Task WorkerLoopAsync(string name, string homeName, uint homeId, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string? session = null;
                try
                {
                    this.status = "正在验证银山雀身份…";
                    session = await WakeAsync(name, homeName, homeId, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this.log.Debug(ex, "[我不是猎神] 银山雀身份验证请求失败");
                    this.status = "验证失败：" + ex.Message;
                }

                if (string.IsNullOrEmpty(session))
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                    continue;
                }

                IMqttClient? client = null;
                try
                {
                    client = new MqttFactory().CreateMqttClient();
                    var options = new MqttClientOptionsBuilder()
                        .WithCredentials(session, SilverDasherWeaver.Seal(session, name + homeName))
                        .WithTls(tls => tls.SslProtocol = SslProtocols.Tls12)
                        .WithWebSocketServer(TreeEndpoint)
                        .Build();
                    await client.ConnectAsync(options, ct).ConfigureAwait(false);
                    this.connected = true;
                    this.nextScanAt = DateTime.MinValue;
                    this.status = "已连接，等待附近狩猎怪…";
                    this.log.Information("[我不是猎神] 银山雀上报：已连接（{Character} @ {World}）", name, homeName);
                    await this.FetchReportSettingsAsync(session, ct).ConfigureAwait(false);

                    while (client.IsConnected && !ct.IsCancellationRequested)
                    {
                        while (this.outbox.TryDequeue(out var json))
                        {
                            if (!client.IsConnected)
                            {
                                this.outbox.Enqueue(json);
                                break;
                            }
                            try
                            {
                                var payload = SilverDasherWeaver.Weave(json, session);
                                var message = new MqttApplicationMessageBuilder()
                                    .WithTopic("upload/u/" + session)
                                    .WithPayload(payload)
                                    .Build();
                                await client.PublishAsync(message, ct).ConfigureAwait(false);
                                Interlocked.Increment(ref this.sentCount);
                                Interlocked.Exchange(ref this.lastSentAtTicks, DateTime.UtcNow.Ticks);
                                this.status = $"已连接 · 已发送 {this.SentCount} 条";
                            }
                            catch
                            {
                                this.outbox.Enqueue(json);
                                throw;
                            }
                        }
                        await Task.Delay(500, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this.log.Warning(ex, "[我不是猎神] 银山雀上报连接失败");
                    this.status = "连接失败：" + ex.Message;
                }
                finally
                {
                    this.connected = false;
                    if (client is not null)
                    {
                        try
                        {
                            if (client.IsConnected)
                                await client.DisconnectAsync().ConfigureAwait(false);
                        }
                        catch
                        {
                            // best effort on a broken connection
                        }
                        client.Dispose();
                    }
                }

                await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 银山雀上报模块异常");
            this.status = "上报模块异常：" + ex.Message;
        }
        finally
        {
            this.connected = false;
        }
    }

    private static async Task<string?> WakeAsync(string name, string homeName, uint homeId, CancellationToken ct)
    {
        var body = WakeEndpoint + "&i=" + SilverDasherWeaver.Judge() + "&n=" + name + "&s=" + homeId +
                   "&v=" + SilverDasherWeaver.Seal(homeName, name) + "&ve=" +
                   HuntReportProtocol.WireVersion.ToString(CultureInfo.InvariantCulture);
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        using var response = await Http.PostAsync(WakeEndpoint, content, ct).ConfigureAwait(false);
        var text = (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"wake HTTP {(int)response.StatusCode}");
        if (text.Length == 16)
            return text;

        // The server's short status words are stable in SilverDasher's implementation.
        var reason = text switch
        {
            "Banned" => "账号被暂时禁止使用银山雀",
            "Left" => "账号已被银山雀永久禁止",
            "Expired" => "上报协议版本已过期",
            "Blocked" => "当前网络被银山雀暂时限制",
            _ when text.StartsWith("Blocked", StringComparison.Ordinal) => "当前网络被银山雀暂时限制",
            _ => "银山雀认证失败",
        };
        throw new InvalidOperationException(reason + (string.IsNullOrEmpty(text) ? string.Empty : "：" + text));
    }

    private async Task FetchReportSettingsAsync(string session, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, PluginSettingsEndpoint);
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return;
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (document.RootElement.TryGetProperty("hunt_report_seconds", out var value) &&
                value.TryGetInt32(out var seconds) && seconds >= 6 && seconds <= 60 && seconds % 6 == 0)
                this.reportIntervalSeconds = seconds;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.log.Debug(ex, "[我不是猎神] 银山雀上报读取间隔设置失败，使用默认 6 秒");
        }
    }

    private async Task RefreshTriggerPolicyAsync()
    {
        try
        {
            var json = await Http.GetStringAsync(TriggerPolicyEndpoint).ConfigureAwait(false);
            var parsed = new Dictionary<uint, HashSet<int>>();
            using var document = JsonDocument.Parse(json);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!uint.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var territory) ||
                    property.Value.ValueKind != JsonValueKind.Array)
                    continue;
                var ids = new HashSet<int>();
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.TryGetInt32(out var id)) ids.Add(id);
                }
                if (ids.Count > 0) parsed[territory] = ids;
            }
            if (parsed.Count > 0)
            {
                this.triggerPolicy = parsed;
            }
        }
        catch (Exception ex)
        {
            this.nextPolicyFetchAt = DateTime.UtcNow.Add(PolicyRetryInterval);
            this.log.Debug(ex, "[我不是猎神] 银山雀触发怪上报策略拉取失败");
        }
        finally
        {
            Interlocked.Exchange(ref this.policyFetchInFlight, 0);
        }
    }

    private void ScanOnce(DateTime now)
    {
        if (!this.clientState.IsLoggedIn || !this.playerState.IsLoaded) return;
        var territory = this.clientState.TerritoryType;
        if (territory == 0) return;
        var instance = (uint)this.clientState.Instance;
        var world = this.playerState.CurrentWorld.Value.RowId;
        if (world == 0) return;

        if (territory != this.lastTerritory || instance != this.lastInstance)
        {
            this.currentMobs.Clear();
            this.deadTriggerMobs.Clear();
            this.lastTerritory = territory;
            this.lastInstance = instance;
        }

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var nowSeconds = nowMs / 1000;
        var policy = this.triggerPolicy;
        policy.TryGetValue(territory, out var allowedTriggerIds);
        var seen = new HashSet<string>();
        foreach (var gameObject in this.objectTable)
        {
            if (gameObject is not Dalamud.Game.ClientState.Objects.Types.IBattleNpc npc) continue;
            if (npc.MaxHp == 0 || npc.OwnerId != 0) continue;
            var nameId = (int)npc.NameId;
            var actor = (uint)npc.GameObjectId;

            if (this.mobs.TryGet(nameId, out _))
            {
                var key = this.MobKey(nameId, territory, instance, actor);
                seen.Add(key);
                var health = (int)Math.Ceiling((double)npc.CurrentHp / npc.MaxHp * 100d);
                var (x, y) = GetMapCoordinates(npc);
                if (!this.currentMobs.TryGetValue(key, out var tracked))
                {
                    tracked = new TrackedMob { Id = nameId, Territory = territory, Instance = instance, Actor = actor };
                    this.currentMobs.Add(key, tracked);
                }
                tracked.Health = health;
                tracked.X = x;
                tracked.Y = y;
                if (health == 0)
                {
                    this.outbox.Enqueue(HuntReportProtocol.BuildHuntMessage(nameId, 0, territory, instance, world,
                        x, y, actor, nowSeconds));
                    this.currentMobs.Remove(key);
                }
            }

            if (allowedTriggerIds is not null && allowedTriggerIds.Contains(nameId))
            {
                if (this.deadTriggerMobs.TryGetValue(actor, out var diedAt))
                {
                    if (npc.CurrentHp != 0 && now - diedAt >= RearmDelay)
                        this.deadTriggerMobs.Remove(actor);
                }
                else if (npc.CurrentHp == 0)
                {
                    this.deadTriggerMobs[actor] = now;
                    this.outbox.Enqueue(HuntReportProtocol.BuildMobDeathMessage(nameId, territory, world, instance,
                        0, actor, nowMs));
                }
            }
        }

        foreach (var key in this.currentMobs.Keys.Where(key => !seen.Contains(key)).ToList())
            this.currentMobs.Remove(key);

        // SilverDasher's periodic ReportMobStatus sends the current observed HP for
        // every hunt mob it can see. Deaths were queued above and are already removed.
        foreach (var tracked in this.currentMobs.Values)
        {
            this.outbox.Enqueue(HuntReportProtocol.BuildHuntMessage(tracked.Id, tracked.Health, tracked.Territory,
                tracked.Instance, world, tracked.X, tracked.Y, tracked.Actor, nowSeconds));
        }
    }

    private static (int X, int Y) GetMapCoordinates(Dalamud.Game.ClientState.Objects.Types.IBattleNpc npc)
    {
        try
        {
            var map = npc.GetMapCoordinates(false);
            return ((int)MathF.Round(map.X * 100f), (int)MathF.Round(map.Y * 100f));
        }
        catch
        {
            return ((int)((npc.Position.X * 0.02f + 21.5f) * 100f),
                (int)((npc.Position.Z * 0.02f + 21.5f) * 100f));
        }
    }

    private string MobKey(int mobId, uint territory, uint instance, uint actor) =>
        $"{territory}-{mobId}-{instance}-{actor}";

    private void StopWorker(string newStatus)
    {
        CancellationTokenSource? cts;
        lock (this.workerGate)
        {
            cts = this.workerCts;
            this.workerCts = null;
            this.workerTask = null;
        }
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }
        this.connected = false;
        this.identity = string.Empty;
        this.status = newStatus;
        this.ResetScanState();
    }

    private void ResetScanState()
    {
        this.currentMobs.Clear();
        this.deadTriggerMobs.Clear();
        this.lastTerritory = 0;
        this.lastInstance = 0;
        this.nextScanAt = DateTime.MinValue;
        while (this.outbox.TryDequeue(out _)) { }
    }

    public void Dispose()
    {
        if (this.disposed) return;
        this.disposed = true;
        Task? task;
        lock (this.workerGate)
        {
            task = this.workerTask;
            this.workerCts?.Cancel();
            this.workerCts = null;
            this.workerTask = null;
        }
        try { task?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        this.connected = false;
        this.status = "未开启";
        this.ResetScanState();
    }

    private sealed class TrackedMob
    {
        public int Id;
        public uint Territory;
        public uint Instance;
        public uint Actor;
        public int Health;
        public int X;
        public int Y;
    }
}
