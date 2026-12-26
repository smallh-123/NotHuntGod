using Dalamud.Game.Command;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using NotHuntGod.UI;

namespace NotHuntGod;

public sealed class Plugin : IDalamudPlugin
{
    public const string PrimaryCommand = "/nhg";

    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static ICommandManager CommandManager { get; private set; } = null!;

    [PluginService]
    internal static IChatGui ChatGui { get; private set; } = null!;

    [PluginService]
    internal static ITextureProvider TextureProvider { get; private set; } = null!;

    [PluginService]
    internal static IPluginLog Log { get; private set; } = null!;

    [PluginService]
    internal static IPlayerState PlayerState { get; private set; } = null!;

    [PluginService]
    internal static IFramework Framework { get; private set; } = null!;

    [PluginService]
    internal static ICondition Condition { get; private set; } = null!;

    [PluginService]
    internal static IUnlockState UnlockState { get; private set; } = null!;

    [PluginService]
    internal static IClientState ClientState { get; private set; } = null!;

    [PluginService]
    internal static IDataManager DataManager { get; private set; } = null!;

    [PluginService]
    internal static IGameGui GameGui { get; private set; } = null!;

    [PluginService]
    internal static IPartyList PartyList { get; private set; } = null!;

    [PluginService]
    internal static IObjectTable ObjectTable { get; private set; } = null!;

    /// <summary>Optional Lifestream IPC bridge (same-world tp + cross-world TPAndChangeWorld).</summary>
    public static LifestreamIpc Lifestream { get; private set; } = null!;

    /// <summary>Cross-server Lifestream change + nearest-aetheryte AetheryteLinkInChat coordination.</summary>
    public static HuntTravelService Travel { get; private set; } = null!;

    /// <summary>Static S-rank spawn-point library (47 open-world maps, S spawn points only).</summary>
    public static HuntSpawnPointLibrary SpawnPointLibrary { get; private set; } = null!;

    /// <summary>Player-recorded fixed S waiting points, keyed by the nearest spawn point.</summary>
    public static HuntWaitPointService WaitPoints { get; private set; } = null!;

    /// <summary>Hunt achievement catalog + completion/progress state + favourite persistence.</summary>
    public static HuntAchievementService Achievements { get; private set; } = null!;

    /// <summary>New-appearance alerts with selectable in-game sounds and Windows tray notifications.</summary>
    public static HuntAlertService Alerts { get; private set; } = null!;

    /// <summary>One-click Party Finder recruitment in the fixed monster-hunt category.</summary>
    public static HuntRecruitService Recruit { get; private set; } = null!;

    /// <summary>One-click leave-party button and its Party Finder cancellation flow.</summary>
    public static PartyLeaveService PartyLeave { get; private set; } = null!;

    private readonly List<string> registeredCommands = [];
    private bool worldReadErrorLogged;

    public Plugin()
    {
        // Dalamud loads plugins from bytes in a collectible context, so
        // Assembly.Location is empty (and AppContext.BaseDirectory points at
        // the game directory). Use the plugin interface's own DLL location.
        var pluginDirectory = PluginInterface.AssemblyLocation?.DirectoryName;
        if (string.IsNullOrWhiteSpace(pluginDirectory))
            pluginDirectory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if (string.IsNullOrWhiteSpace(pluginDirectory))
            pluginDirectory = AppContext.BaseDirectory;

        this.Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (this.Config.Version < 2)
        {
            // v0.2.01: the old pre-filled default was removed; keep custom comments intact.
            if (string.Equals(this.Config.HuntRecruitComment, "狩猎S级恶名精英，请勿提前开怪", StringComparison.Ordinal))
                this.Config.HuntRecruitComment = string.Empty;
            this.Config.Version = 2;
            this.Config.Save();
        }
        var dataPath = Path.Combine(pluginDirectory, "Data", "hunts.json");
        var worldsPath = Path.Combine(pluginDirectory, "Data", "worlds.json");
        var mobsPath = Path.Combine(pluginDirectory, "Data", "mobs.json");
        var spawnPointsPath = Path.Combine(pluginDirectory, "Data", "s_spawn_points.json");
        var ssSpawnPointsPath = Path.Combine(pluginDirectory, "Data", "ss_spawn_points.json");
        var worlds = WorldCatalog.Load(worldsPath);
        var mobs = MobCatalog.Load(mobsPath);
        try
        {
            SpawnPointLibrary = HuntSpawnPointLibrary.Combine(
                HuntSpawnPointLibrary.Load(spawnPointsPath),
                HuntSpawnPointLibrary.Load(ssSpawnPointsPath));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[我不是猎神] 读取 S / SS 刷新点点位库失败，固定等待点位功能暂不可用");
            SpawnPointLibrary = HuntSpawnPointLibrary.Empty();
        }
        WaitPoints = new HuntWaitPointService(SpawnPointLibrary, this.Config, DataManager, ObjectTable,
            ClientState, Log);

        this.Controller = new HuntController(dataPath, worlds, mobs, this.Config);
        this.Live = new LiveHuntClient(worlds, mobs, PluginInterface, DataManager, Log);
        this.Icons = new HuntIcons(TextureProvider, pluginDirectory);
        Alerts = new HuntAlertService(this.Controller, this.Config, Log);
        Recruit = new HuntRecruitService(this.Config, Log, GameGui);
        PartyLeave = new PartyLeaveService(this.Config, PartyList, PlayerState, Condition, GameGui, ChatGui, Log);
        Achievements = new HuntAchievementService(Path.Combine(pluginDirectory, "Data", "achievements.json"), this.Config, Log);
        Lifestream = new LifestreamIpc(PluginInterface, Log);
        var navex = new HuntNavexService(new NavexIpc(PluginInterface, Log), ObjectTable, WaitPoints, this.Config, Log);
        Travel = new HuntTravelService(Lifestream, new AetheryteLinkIpc(PluginInterface, Log), navex, Log);
        var achievementWindow = new AchievementWindow(Achievements);
        this.AchievementsWindow = achievementWindow;
        this.Settings = new SettingsWindow(this.Controller, this.Icons, pluginDirectory, this.Live);
        MainWindow? mainWindow = null;
        MiniWindow? miniWindow = null;
        mainWindow = new MainWindow(this.Controller, this.Icons, this.Settings, this.Live, () =>
        {
            if (miniWindow is null) return;
            mainWindow!.IsOpen = false;
            miniWindow.IsOpen = true;
        }, () => achievementWindow.IsOpen = !achievementWindow.IsOpen);
        miniWindow = new MiniWindow(this.Controller, this.Live,
            openMain: () =>
            {
                if (mainWindow is null) return;
                miniWindow!.IsOpen = false;
                mainWindow.ShowLiveView();
            },
            openDetail: hunt =>
            {
                if (mainWindow is null) return;
                miniWindow!.IsOpen = false;
                mainWindow.OpenSDetail(hunt);
            });
        this.MainWindow = mainWindow;
        this.MiniWindow = miniWindow;
        SsView = new SsWindow(this.Controller, this.Live);

        this.Windows.AddWindow(this.MainWindow);
        this.Windows.AddWindow(this.MiniWindow);
        this.Windows.AddWindow(this.Settings);
        this.Windows.AddWindow(this.AchievementsWindow);
        this.Windows.AddWindow(SsView);

        PluginInterface.UiBuilder.OpenMainUi += this.OnOpenMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += this.OnOpenConfigUi;
        PluginInterface.UiBuilder.Draw += this.Windows.Draw;

        if (CommandManager.AddHandler(PrimaryCommand, new CommandInfo(this.OnCommand)
            {
                HelpMessage = "打开/关闭 我不是猎神。子命令：mini / refresh / settings / help。",
            }))
        {
            this.registeredCommands.Add(PrimaryCommand);
        }
        else
        {
            Log.Warning("[我不是猎神] 命令 /nhg 注册失败（可能被其他插件占用）；仍可从插件列表打开窗口。");
        }

        // Open once on load so a fresh dev-plugin import immediately shows the desktop.
        this.MainWindow.IsOpen = true;
        Framework.Update += this.OnFrameworkUpdate;
        this.Live.Start();
        this.WriteLoadReport(pluginDirectory, dataPath, worldsPath, mobsPath);
    }

    public Configuration Config { get; }

    public HuntController Controller { get; }

    public HuntIcons Icons { get; }

    public LiveHuntClient Live { get; }

    public SettingsWindow Settings { get; }

    public AchievementWindow AchievementsWindow { get; }

    public MainWindow MainWindow { get; }

    public MiniWindow MiniWindow { get; }

    public static SsWindow SsView { get; private set; } = null!;

    public WindowSystem Windows { get; } = new("NotHuntGod");

    public void Dispose()
    {
        Framework.Update -= this.OnFrameworkUpdate;
        Travel.Dispose();
        Achievements.FlushCache();
        this.Live.Dispose();
        PartyLeave.CancelPending();
        Alerts.Dispose();

        PluginInterface.UiBuilder.OpenMainUi -= this.OnOpenMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OnOpenConfigUi;
        PluginInterface.UiBuilder.Draw -= this.Windows.Draw;

        foreach (var command in this.registeredCommands)
            CommandManager.RemoveHandler(command);

        this.Windows.RemoveAllWindows();
    }

    private void OnOpenMainUi() => this.MainWindow.IsOpen = true;

    private void OnOpenConfigUi() => this.Settings.IsOpen = true;

    /// <summary>Format a hunt line the same way the user requested: S name HP 100% territoryserver.</summary>
    public static string FormatEchoHunt(string rank, string name, int hpPercent, string territory, string server)
    {
        var prefix = HuntController.IsSClassRank(rank) ? "S" : rank;
        return $"{prefix} {name} HP {hpPercent}% {territory}\uE0BB{server}";
    }

    /// <summary>True while the player is actually inside a duty; left-click travel is disabled then.</summary>
    public static bool IsInDuty()
    {
        try
        {
            return Condition.Any(ConditionFlag.BoundByDuty, ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Build the Echo line. It embeds a native MapLinkPayload (territory + map + latest coordinates)
    /// so Divination.AetheryteLinkInChat recognizes the message, followed by the world name in plain text.
    /// </summary>
    public static SeString BuildEchoMessage(string rank, string name, int hpPercent, string territory, string server,
        uint territoryTypeId, uint mapId, float x, float y)
    {
        var prefix = HuntController.IsSClassRank(rank) ? "S" : rank;
        var builder = new SeStringBuilder().AddText($"{prefix} {name} HP {hpPercent}% ");
        var linked = false;
        if (Plugin.PlayerState.IsLoaded && territoryTypeId > 0 && mapId > 0)
        {
            try
            {
                builder.Add(new MapLinkPayload(territoryTypeId, mapId, x, y, 0.05f));
                linked = true;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "[我不是猎神] 无法构建地图坐标链接，改用文字输出");
            }
        }
        if (!linked)
            builder.AddText(territory);
        builder.AddText("\uE0BB" + server);
        return builder.Build();
    }

    /// <summary>Write the Echo line (with a clickable map link) into the local Echo ("默语") chat log.</summary>
    public static void EchoHunt(string rank, string name, int hpPercent, string territory, string server,
        uint territoryTypeId, uint mapId, float x, float y)
    {
        var message = BuildEchoMessage(rank, name, hpPercent, territory, server, territoryTypeId, mapId, x, y);
        try
        {
            ChatGui.Print(new XivChatEntry { Type = XivChatType.Echo, Message = message });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[我不是猎神] 输出到默语失败");
        }
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "refresh":
                this.Live.RequestRefresh();
                this.MainWindow.IsOpen = true;
            ChatGui.Print("[我不是猎神] 已请求 Omni 刷新狩猎快照。");
                break;
            case "mini":
                this.MainWindow.IsOpen = false;
                this.MiniWindow.IsOpen = true;
                break;
            case "settings":
                this.Settings.IsOpen = true;
                break;
            case "help":
                ChatGui.Print("[我不是猎神] /nhg 开关主窗 · /nhg mini 精简模式 · /nhg refresh 立即刷新快照 · /nhg settings 设置");
                break;
            default:
                if (this.MiniWindow.IsOpen)
                {
                    this.MiniWindow.IsOpen = false;
                    this.MainWindow.ShowLiveView();
                }
                else
                {
                    this.MainWindow.Toggle();
                }
                break;
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        try
        {
            if (PlayerState.IsLoaded)
            {
                var current = PlayerState.CurrentWorld.Value.Name.ToString();
                if (string.IsNullOrWhiteSpace(current) || !this.Controller.SetCurrentWorldByName(current))
                {
                    var home = PlayerState.HomeWorld.Value.Name.ToString();
                    if (!string.IsNullOrWhiteSpace(home))
                        this.Controller.SetCurrentWorldByName(home);
                }
            }
        }
        catch (Exception ex)
        {
            if (!this.worldReadErrorLogged)
            {
                this.worldReadErrorLogged = true;
                Log.Warning(ex, "[我不是猎神] 读取当前世界失败；暂时使用默认世界 神意之地");
            }
        }

        var snapshot = this.Live.TakePendingSnapshot();
        if (snapshot is not null)
        {
            this.Controller.ApplyLiveSnapshot(snapshot);
            Alerts.OnAppeared(this.Controller.TakeAppearedSightings());
        }
        var vanished = this.Controller.TakeVanishedSightings();
        if (vanished.Count > 0 && PlayerState.IsLoaded)
        {
            uint vanishedTerritory;
            try
            {
                vanishedTerritory = ClientState.TerritoryType;
            }
            catch
            {
                vanishedTerritory = 0;
            }
            if (vanished.Any(s => s.WorldId == this.Controller.CurrentWorldId &&
                                  (vanishedTerritory == 0 || s.TerritoryId == (int)vanishedTerritory) &&
                                  LiveSnapshotParser.IsTrackedRank(s.Rank)))
                Achievements.NotifyLocalSightingRemoved();
        }
        var kills = this.Live.TakePendingKills();
        if (kills.Count > 0 && PlayerState.IsLoaded)
        {
            uint territoryId;
            try
            {
                territoryId = ClientState.TerritoryType;
            }
            catch
            {
                territoryId = 0;
            }
            var localKills = kills
                .Where(s => s.WorldId == this.Controller.CurrentWorldId &&
                            (territoryId == 0 || s.TerritoryId == (int)territoryId))
                .ToList();
            if (localKills.Count > 0)
                Achievements.NotifyHuntKills(localKills);
        }
        Achievements.Update();
        Plugin.Travel.Update();
        Recruit.Update();
        PartyLeave.Update();
        this.Controller.PersistFilterStateIfChanged();
    }

    private void WriteLoadReport(string pluginDirectory, string dataPath, string worldsPath, string mobsPath)
    {
        try
        {
            var reportPath = Path.Combine(PluginInterface.GetPluginConfigDirectory(), "load-report.txt");
            var lines = new[]
            {
                $"time: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}",
            $"plugin: 我不是猎神 v0.4.06 (live OmniToolbox HuntShare IPC; S-class includes SS/SSMinion, Lifestream left-click uses aetheryte world visit incl. 7.58+ cross-DC worlds, Echo line `S name HP N% territory<flower>server`)",
                $"pluginDirectory: {pluginDirectory}",
                $"hunts: {this.Controller.Hunts.Count} (active {this.Controller.Hunts.Count(h => h.Active)}, idle {this.Controller.Hunts.Count(h => !h.Active)})",
                $"data: {dataPath} (exists={File.Exists(dataPath)})",
                $"worlds: {worldsPath} (count {this.Controller.Worlds.Count})",
                $"mobs: {mobsPath} (count {this.Controller.Mobs.All.Count})",
                $"spawn_points: {SpawnPointLibrary.TerritoryCount} territories / {SpawnPointLibrary.PointCount} points (S/SS)",
                $"fixed_wait_points: {WaitPoints.SavedCount}",
                $"live: {LiveHuntClient.SourceName}",
                $"icons: {this.Icons.Directory}",
                $"window: {this.MainWindow.IsOpen}",
            };
            File.WriteAllLines(reportPath, lines);
            Log.Information("[我不是猎神] 实时快照版已加载：{Count} 只 S 级，图标目录 {Icons}，数据源 {Endpoint}", this.Controller.Hunts.Count, this.Icons.Directory, LiveHuntClient.SourceName);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[我不是猎神] 写 load-report.txt 失败（不影响主窗）");
        }
    }
}
