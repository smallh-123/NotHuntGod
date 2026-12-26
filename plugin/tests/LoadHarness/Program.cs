using System.Reflection;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

// Minimal out-of-game load harness: inject DispatchProxy stubs into the
// [PluginService] static properties, really call Plugin(), then Dispose().
// This catches "plugin throws immediately on load" errors; it does not draw.
var pluginDll = args.Length > 0 ? Path.GetFullPath(args[0]) : string.Empty;
var dalamudHome = args.Length > 1 ? args[1] : Environment.GetEnvironmentVariable("DALAMUD_HOME") ?? string.Empty;
var liveCheck = args.Skip(2).Any(a => string.Equals(a, "--live", StringComparison.OrdinalIgnoreCase));
if (!File.Exists(pluginDll) || !Directory.Exists(dalamudHome))
{
    Console.WriteLine("usage: dotnet run -- <NotHuntGod.dll> <DALAMUD_HOME>");
    return 2;
}

var pluginDirectory = Path.GetDirectoryName(pluginDll)!;
AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
{
    var name = new AssemblyName(eventArgs.Name).Name;
    if (string.IsNullOrEmpty(name)) return null;
    foreach (var directory in new[] { pluginDirectory, dalamudHome })
    {
        var candidate = Path.Combine(directory, name + ".dll");
        if (File.Exists(candidate)) return Assembly.LoadFrom(candidate);
    }
    return null;
};

// Load from bytes like Dalamud's LocalPlugin does: Assembly.Location is then
// empty, which is exactly the condition that broke the first dist build.
var assembly = Assembly.Load(File.ReadAllBytes(pluginDll));
var pluginType = assembly.GetType("NotHuntGod.Plugin") ?? throw new InvalidOperationException("NotHuntGod.Plugin not found");
var configurationDirectory = Path.Combine(AppContext.BaseDirectory, "harness-output", "nhg-load-harness-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(configurationDirectory);

var commands = new Dictionary<string, IReadOnlyCommandInfo>();
var commandManager = Stub.Create<ICommandManager>();
((Stub)(object)commandManager).Custom = (method, methodArgs) => method.Name switch
{
    "AddHandler" when methodArgs is [string name, CommandInfo info, ..] => commands.ContainsKey(name) ? (true, (object?)false) : (Add(name, info), true),
    "RemoveHandler" when methodArgs is [string name, ..] => (true, (object?)commands.Remove(name)),
    _ => (false, null),
};

bool Add(string name, IReadOnlyCommandInfo info) { commands[name] = info; return true; }

var chatGui = Stub.Create<IChatGui>();
var printedChatEntries = new List<XivChatEntry>();
((Stub)(object)chatGui).Custom = (method, methodArgs) =>
{
    if (method.Name == "Print" && methodArgs is not null && methodArgs.OfType<XivChatEntry>().FirstOrDefault() is { } entry)
    {
        printedChatEntries.Add(entry);
        return (true, (object?)null);
    }
    return (false, null);
};
var textureProvider = Stub.Create<ITextureProvider>();
var pluginLog = Stub.Create<IPluginLog>();
var playerState = Stub.Create<IPlayerState>();
var condition = Stub.Create<ICondition>();
var unlockState = Stub.Create<IUnlockState>();
var clientState = Stub.Create<IClientState>();
var dataManager = Stub.Create<IDataManager>();
var gameGui = Stub.Create<IGameGui>();
var partyList = Stub.Create<IPartyList>();
var objectTable = Stub.Create<IObjectTable>();
var framework = Stub.Create<IFramework>();
Delegate? frameworkUpdateHandler = null;
((Stub)(object)framework).Custom = (method, methodArgs) =>
{
    if (method.Name == "add_Update")
    {
        frameworkUpdateHandler = methodArgs?.FirstOrDefault() as Delegate;
        return (true, (object?)null);
    }
    if (method.Name == "remove_Update")
    {
        frameworkUpdateHandler = null;
        return (true, (object?)null);
    }
    return (false, null);
};
var uiBuilder = Stub.Create<IUiBuilder>();
var pluginInterface = Stub.Create<IDalamudPluginInterface>();
var ipcActions = new List<(string Name, object?[]? Args)>();
var ipcFuncResults = new Dictionary<string, bool>(StringComparer.Ordinal);
var ipcFuncHandlers = new Dictionary<string, Func<object?[]?, object?>>(StringComparer.Ordinal);
((Stub)(object)pluginInterface).Custom = (method, methodArgs) =>
{
    switch (method.Name)
    {
        case "get_UiBuilder": return (true, (object?)uiBuilder);
        case "GetPluginConfigDirectory": return (true, (object?)configurationDirectory);
        case "GetPluginConfig": return (true, (object?)null);
        case "SavePluginConfig": return (true, (object?)null);
        case "get_AssemblyLocation": return (true, (object?)new FileInfo(pluginDll));
    }

    if (method.Name.StartsWith("GetIpcSubscriber", StringComparison.Ordinal) &&
        methodArgs is [string ipcName, ..])
    {
        var subscriber = Stub.Create(method.ReturnType);
        ((Stub)subscriber).Custom = (subMethod, subArgs) =>
        {
            if (subMethod.Name is "get_HasAction" or "get_HasFunction") return (true, (object?)true);
            if (subMethod.Name == "InvokeAction")
            {
                ipcActions.Add((ipcName, subArgs));
                return (true, (object?)null);
            }
            if (subMethod.Name == "InvokeFunc")
            {
                ipcActions.Add((ipcName, subArgs));
                if (ipcFuncHandlers.TryGetValue(ipcName, out var handler))
                    return (true, handler(subArgs));
                return (true, (object?)(ipcFuncResults.TryGetValue(ipcName, out var result) && result));
            }
            return (false, null);
        };
        return (true, subscriber);
    }

    return (false, null);
};

var services = new Dictionary<string, object>
{
    ["IDalamudPluginInterface"] = pluginInterface,
    ["ICommandManager"] = commandManager,
    ["IChatGui"] = chatGui,
    ["ITextureProvider"] = textureProvider,
    ["IPluginLog"] = pluginLog,
    ["IPlayerState"] = playerState,
    ["ICondition"] = condition,
    ["IUnlockState"] = unlockState,
    ["IClientState"] = clientState,
    ["IDataManager"] = dataManager,
    ["IGameGui"] = gameGui,
    ["IPartyList"] = partyList,
    ["IObjectTable"] = objectTable,
    ["IFramework"] = framework,
};
var injected = 0;
foreach (var property in pluginType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
{
    if (property.GetCustomAttributes().All(a => a.GetType().Name != "PluginServiceAttribute")) continue;
    if (!services.TryGetValue(property.PropertyType.Name, out var service))
        throw new InvalidOperationException("No stub for " + property.PropertyType.Name);
    property.SetValue(null, service);
    injected++;
}

object? plugin = null;
try
{
    plugin = Activator.CreateInstance(pluginType);
    Console.WriteLine($"ok - plugin constructed ({injected} services injected)");
    Console.WriteLine($"ok - commands registered: {string.Join(", ", commands.Keys)}");
    var controller = pluginType.GetProperty("Controller")!.GetValue(plugin)!;
    var hunts = (System.Collections.ICollection)controller.GetType().GetProperty("Hunts")!.GetValue(controller)!;
    if (hunts.Count != 47) throw new InvalidOperationException("hunts count " + hunts.Count);
    Console.WriteLine("ok - controller loaded 47 hunts");
    var spawnPointData = pluginType.GetProperty("SpawnPointLibrary", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    if ((int)spawnPointData.GetType().GetProperty("TerritoryCount")!.GetValue(spawnPointData)! != 47 ||
        (int)spawnPointData.GetType().GetProperty("PointCount")!.GetValue(spawnPointData)! != 824)
        throw new InvalidOperationException("spawn point libraries did not load 47 maps / 824 S+SS points");
    Console.WriteLine("ok - S/SS spawn point library loaded: 47 maps / 824 points (no SSMinion library)");
    foreach (var windowName in new[] { "MainWindow", "MiniWindow", "Settings" })
    {
        if (pluginType.GetProperty(windowName)?.GetValue(plugin) is null)
            throw new InvalidOperationException(windowName + " was not created");
    }
    Console.WriteLine("ok - MainWindow, MiniWindow and Settings were constructed");
    if (pluginType.GetProperty("PartyLeave", BindingFlags.Public | BindingFlags.Static)!.GetValue(null) is null)
        throw new InvalidOperationException("one-click party leave service was not created");
    var pluginConfig = pluginType.GetProperty("Config")!.GetValue(plugin)!;
    if (pluginConfig.GetType().GetProperty("HuntLeavePartyEnabled")!.GetValue(pluginConfig) is not true)
        throw new InvalidOperationException("one-click party leave button should default to visible");
    Console.WriteLine("ok - one-click party leave service exists and the visibility switch defaults on");
    var miniWindow = pluginType.GetProperty("MiniWindow")!.GetValue(plugin)!;
    var miniWindowName = (string)miniWindow.GetType().GetProperty("WindowName")!.GetValue(miniWindow)!;
    if (miniWindowName.Contains("精简", StringComparison.Ordinal))
        throw new InvalidOperationException("mini window title still has suffix: " + miniWindowName);
    Console.WriteLine("ok - mini window title suffix removed");
    if (pluginType.GetProperty("SsView", BindingFlags.Public | BindingFlags.Static)!.GetValue(null) is null)
        throw new InvalidOperationException("standalone SS / SSMinion window was not created");
    Console.WriteLine("ok - standalone SS / SSMinion window registered");
    var dependencyType = assembly.GetType("NotHuntGod.PluginDependencies")!;
    var exposedStub = Stub.Create<IExposedPlugin>();
    ((Stub)(object)exposedStub).Custom = (method, _) => method.Name switch
    {
        "get_InternalName" => (true, (object?)"Lifestream"),
        "get_IsLoaded" => (true, (object?)true),
        "get_Version" => (true, (object?)new Version(2, 6, 0, 18)),
        _ => (false, null),
    };
    var dependencyResult = (System.Collections.IList)dependencyType.GetMethod("Evaluate")!
        .Invoke(null, new object?[] { new List<IExposedPlugin> { exposedStub } })!;
    var dependencyFound = false;
    var dependencyListsOmni = false;
    var dependencyListsNavex = false;
    foreach (var status in dependencyResult)
    {
        var internalName = (string)status.GetType().GetProperty("InternalName")!.GetValue(status)!;
        var state = status.GetType().GetProperty("State")!.GetValue(status)!.ToString();
        if (internalName == "Lifestream") dependencyFound = state == "Enabled";
        if (internalName == "AetheryteLinkInChat") dependencyFound &= state == "Missing";
        if (internalName == "OmniToolbox") dependencyListsOmni = state == "Missing";
        if (internalName == "Navex") dependencyListsNavex = state == "Missing";
    }
    if (!dependencyFound || !dependencyListsOmni || !dependencyListsNavex) throw new InvalidOperationException("prerequisite plugin status detection failed");
    Console.WriteLine("ok - About prerequisite plugin detection (Lifestream enabled, AetheryteLinkInChat missing)");
    var achievementService = pluginType.GetProperty("Achievements", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)
                              ?? throw new InvalidOperationException("Plugin.Achievements was not initialized");
    var achievementList = (System.Collections.ICollection)achievementService.GetType().GetProperty("All")!.GetValue(achievementService)!;
    if (achievementList.Count != 67) throw new InvalidOperationException("achievement catalog count " + achievementList.Count);
    Console.WriteLine("ok - achievement monitor catalog loaded 67 Hunt achievements");
    var toggleFavorite = achievementService.GetType().GetMethod("ToggleFavorite")!;
    var isFavorite = achievementService.GetType().GetMethod("IsFavorite")!;
    toggleFavorite.Invoke(achievementService, new object[] { 964u });
    if (!(bool)isFavorite.Invoke(achievementService, new object[] { 964u })!)
        throw new InvalidOperationException("achievement favourite was not persisted");
    var favouriteCount = ((System.Collections.IEnumerable)achievementService.GetType().GetProperty("Favorites")!.GetValue(achievementService)!)
        .Cast<object>().Count();
    if (favouriteCount != 1) throw new InvalidOperationException("favourite count " + favouriteCount);
    toggleFavorite.Invoke(achievementService, new object[] { 964u });
    Console.WriteLine("ok - favourite toggle adds/removes an achievement for main/mini display");

    // Reload resilience: the last-known achievement progress is restored immediately
    // instead of showing "未完成" while the game re-answers progress requests.
    var cacheConfig = Activator.CreateInstance(pluginConfig.GetType())!;
    var cacheEntryType = assembly.GetType("NotHuntGod.HuntAchievementCacheEntry")!;
    var cacheEntry = Activator.CreateInstance(cacheEntryType)!;
    cacheEntryType.GetProperty("Id")!.SetValue(cacheEntry, 2996u);
    cacheEntryType.GetProperty("Current")!.SetValue(cacheEntry, 1443u);
    cacheEntryType.GetProperty("Max")!.SetValue(cacheEntry, 2000u);
    cacheEntryType.GetProperty("Completed")!.SetValue(cacheEntry, false);
    var cacheList = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(cacheEntryType))!;
    cacheList.Add(cacheEntry);
    cacheConfig.GetType().GetProperty("HuntAchievementCache")!.SetValue(cacheConfig, cacheList);
    var cachedAchievementService = Activator.CreateInstance(achievementService.GetType(),
        Path.Combine(pluginDirectory, "Data", "achievements.json"), cacheConfig, pluginLog)!;
    var cachedAchievement = ((System.Collections.IEnumerable)cachedAchievementService.GetType().GetProperty("All")!
        .GetValue(cachedAchievementService)!).Cast<object>().Single(a =>
        (uint)a.GetType().GetProperty("Id")!.GetValue(a)! == 2996u);
    var cachedLabel = (string)cachedAchievementService.GetType().GetMethod("CompactLabel")!
        .Invoke(cachedAchievementService, new[] { cachedAchievement })!;
    cachedAchievementService.GetType().GetMethod("RequestProgressRefresh")!.Invoke(cachedAchievementService, null);
    var refreshedLabel = (string)cachedAchievementService.GetType().GetMethod("CompactLabel")!
        .Invoke(cachedAchievementService, new[] { cachedAchievement })!;
    if (cachedLabel != "晓月A级精英杀手3 1443/2000" || refreshedLabel != cachedLabel)
        throw new InvalidOperationException("achievement progress cache did not survive reload / refresh: " + cachedLabel);
    Console.WriteLine("ok - cached achievement progress survives reload and progress refresh");

    var alerts = pluginType.GetProperty("Alerts", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)
                 ?? throw new InvalidOperationException("Plugin.Alerts was not initialized");
    var alertsType = alerts.GetType();
    var alertConfig = alertsType.GetProperty("Config")!.GetValue(alerts)!;
    var sightingType = assembly.GetType("NotHuntGod.LiveSighting")!;
    var sightingListType = typeof(List<>).MakeGenericType(sightingType);
    object MakeSightings(params object[] items)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(sightingListType)!;
        foreach (var item in items) list.Add(item);
        return list;
    }
    object MakeSighting(int rawId, string rank, long firstSeenAtMs, string name)
    {
        var value = Activator.CreateInstance(sightingType)!;
        void Set(string field, object? v) => sightingType.GetProperty(field)!.SetValue(value, v);
        Set("RawId", rawId);
        Set("Rank", rank);
        Set("Name", name);
        Set("WorldId", 1176);
        Set("WorldName", "梦羽宝境");
        Set("TerritoryId", 957);
        Set("TerritoryName", "萨维奈岛");
        Set("FirstSeenAtMs", firstSeenAtMs);
        Set("LastUpdatedMs", firstSeenAtMs);
        Set("Progress", 100);
        return value;
    }
    void SetAlertConfig(string name, object? value) => alertConfig.GetType().GetProperty(name)!.SetValue(alertConfig, value);
    var onAppeared = alertsType.GetMethod("OnAppeared")!;
    object? dtHunt = null;
    foreach (var candidate in (System.Collections.IEnumerable)hunts)
    {
        if ((string)candidate.GetType().GetProperty("Exp")!.GetValue(candidate)! == "DT")
        {
            dtHunt = candidate;
            break;
        }
    }
    if (dtHunt is null) throw new InvalidOperationException("No 7.0 S hunt found for alert test");
    var dtRawId = (int)dtHunt.GetType().GetProperty("SonarId")!.GetValue(dtHunt)!;
    var dtName = (string)dtHunt.GetType().GetProperty("Name")!.GetValue(dtHunt)!;

    var playerStateStub = (Stub)(object)playerState;
    var originalPlayerStateCustom = playerStateStub.Custom;
    playerStateStub.Custom = (method, _) => method.Name == "get_IsLoaded" ? (true, (object?)true) : (false, null);
    onAppeared.Invoke(alerts, new object?[] { MakeSightings() }); // first snapshot: baseline only
    SetAlertConfig("HuntAlertsEnabled", true);
    SetAlertConfig("HuntAlertWindowsSoundEnabled", false);
    SetAlertConfig("HuntAlertToastEnabled", false);
    SetAlertConfig("HuntAlertRanks", new List<string> { "S" });
    SetAlertConfig("HuntAlertVersions", new List<string> { "7.0" });
    var newDt = MakeSighting(dtRawId, "S", 990001, dtName);
    onAppeared.Invoke(alerts, new object?[] { MakeSightings(newDt) });
    var alertText = (string)alertsType.GetProperty("LastAlert")!.GetValue(alerts)!;
    if (!alertText.Contains(dtName) || !alertText.Contains("等阶：S") || !alertText.Contains("版本：7.0"))
        throw new InvalidOperationException("appearance alert text was " + alertText);
    var lastAlertField = alertsType.GetField("<LastAlert>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
    lastAlertField.SetValue(alerts, "sentinel");
    onAppeared.Invoke(alerts, new object?[] { MakeSightings(newDt) });
    if ((string)lastAlertField.GetValue(alerts)! != "sentinel")
        throw new InvalidOperationException("an already-known sighting alerted again");
    SetAlertConfig("HuntAlertVersions", new List<string> { "6.0" });
    onAppeared.Invoke(alerts, new object?[] { MakeSightings(MakeSighting(dtRawId, "S", 990002, dtName)) });
    if ((string)lastAlertField.GetValue(alerts)! != "sentinel")
        throw new InvalidOperationException("version filter did not block an alert");
    SetAlertConfig("HuntAlertVersions", new List<string>());
    SetAlertConfig("HuntAlertRanks", new List<string> { "A" });
    onAppeared.Invoke(alerts, new object?[] { MakeSightings(MakeSighting(dtRawId, "S", 990003, dtName)) });
    if ((string)lastAlertField.GetValue(alerts)! != "sentinel")
        throw new InvalidOperationException("rank filter did not block an alert");
    Console.WriteLine("ok - appearance alerts: first snapshot baseline, no repeat while present, rank + version filters, text includes name/rank/version");
    if (alertConfig.GetType().GetProperty("HuntAlertWindowsSoundEnabled") is null)
        throw new InvalidOperationException("Windows notification sound setting was not added");
    Console.WriteLine("ok - alert notification uses the Windows notification sound option (no game SE option)");
    playerStateStub.Custom = originalPlayerStateCustom;
    var recruit = pluginType.GetProperty("Recruit", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)
                  ?? throw new InvalidOperationException("Plugin.Recruit was not initialized");
    var normalizeComment = recruit.GetType().GetMethod("NormalizeComment")!;
    var normalizedComment = (string)normalizeComment.Invoke(null, new object?[] { new string('龙', 100) })!;
    if (System.Text.Encoding.UTF8.GetByteCount(normalizedComment) > 191)
        throw new InvalidOperationException("recruit comment exceeds the native 191-byte buffer");
    var recruitBegin = recruit.GetType().GetMethod("Begin")!;
    var beginArgs = new object?[] { null };
    if ((bool)recruitBegin.Invoke(recruit, beginArgs)! || beginArgs[0] is not string recruitMessage ||
        !recruitMessage.Contains("尚未加载", StringComparison.Ordinal))
        throw new InvalidOperationException("recruit startup guard did not fail safely before login");
    Console.WriteLine("ok - one-click recruit config: comment is UTF-8 bounded to 191 bytes and startup is guarded before login");
    SetAlertConfig("HuntAlertRanks", new List<string>());
    SetAlertConfig("HuntAlertsEnabled", false);

    var echoHunt = pluginType.GetMethod("EchoHunt", BindingFlags.Public | BindingFlags.Static)
                   ?? throw new InvalidOperationException("Plugin.EchoHunt not found");
    echoHunt.Invoke(null, new object[] { "S", "阿格拉俄珀", 100, "伊尔美格", "水晶塔", 816u, 494u, 20.1f, 15.2f });
    var echoEntry = printedChatEntries.LastOrDefault() ?? throw new InvalidOperationException("EchoHunt did not call IChatGui.Print(XivChatEntry)");
    if (echoEntry.Type != XivChatType.Echo) throw new InvalidOperationException("Echo entry type was " + echoEntry.Type);
    var messageValue = echoEntry.GetType().GetProperty("Message")!.GetValue(echoEntry);
    var echoText = messageValue as string
                   ?? messageValue?.GetType().GetProperty("TextValue")?.GetValue(messageValue) as string
                   ?? messageValue?.ToString();
    var echoPayloads = ((System.Collections.IEnumerable?)messageValue?.GetType().GetProperty("Payloads")?.GetValue(messageValue))
        ?.Cast<object>().ToList() ?? [];
    var hasMapLink = echoPayloads.Any(p => p.GetType().Name == "MapLinkPayload");
    Console.WriteLine("echo payload types: " + string.Join(", ", echoPayloads.Select(p => p.GetType().Name)));
    if (!hasMapLink)
    {
        if (echoText != "S 阿格拉俄珀 HP 100% 伊尔美格\uE0BB水晶塔")
            throw new InvalidOperationException("Unexpected Echo fallback message: " + echoText);
        Console.WriteLine("note - MapLinkPayload construction unavailable in the out-of-game harness; fallback text matched");
    }
    else
    {
        Console.WriteLine("ok - EchoHunt embeds a MapLinkPayload for AetheryteLinkInChat plus the server name");
    }
    var formatEchoHunt = pluginType.GetMethod("FormatEchoHunt", BindingFlags.Public | BindingFlags.Static)!;
    var specialEcho = (string)formatEchoHunt.Invoke(null, new object[] { "SSMinion", "克尔的侍从", 47, "叹息海", "海猫茶屋" })!;
    if (specialEcho != "S 克尔的侍从 HP 47% 叹息海\uE0BB海猫茶屋") throw new InvalidOperationException("SSMinion was not mapped to S in Echo: " + specialEcho);
    Console.WriteLine("ok - SSMinion maps to the S prefix in the Echo line");

    var lifestream = pluginType.GetProperty("Lifestream", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)
                     ?? throw new InvalidOperationException("Plugin.Lifestream was not initialized");
    var tryTravel = lifestream.GetType().GetMethod("TryTravel")!;

    ipcActions.Clear();
    var crossArgs = new object?[] { "神意之地", "潮风亭", "迷津", null };
    if (!(bool)tryTravel.Invoke(lifestream, crossArgs)!) throw new InvalidOperationException("cross-world TryTravel returned false");
    var crossCall = ipcActions.LastOrDefault(a => a.Name == "Lifestream.TPAndChangeWorld");
    if (crossCall.Name is null || crossCall.Args is not { Length: 7 } crossIpcArgs ||
        (string?)crossIpcArgs[0] != "潮风亭" || (bool?)crossIpcArgs[1] != false || (string?)crossIpcArgs[2] != "迷津" ||
        (bool?)crossIpcArgs[3] != false || crossIpcArgs[4] is not null || (bool?)crossIpcArgs[5] != true || crossIpcArgs[6] is not null)
        throw new InvalidOperationException("unexpected Lifestream.TPAndChangeWorld call: " + crossCall.Name);
    Console.WriteLine("ok - cross-world click uses aetheryte world visit via Lifestream.TPAndChangeWorld(world, isDcTransfer=false, territory, ..., true, null)");

    ipcActions.Clear();
    var sameArgs = new object?[] { "神意之地", "神意之地", "伊尔美格", null };
    if (!(bool)tryTravel.Invoke(lifestream, sameArgs)!) throw new InvalidOperationException("same-world TryTravel returned false");
    var sameCall = ipcActions.LastOrDefault(a => a.Name == "Lifestream.ExecuteCommand");
    if (sameCall.Name is null || sameCall.Args is not { Length: 1 } sameIpcArgs || (string?)sameIpcArgs[0] != "tp 伊尔美格")
        throw new InvalidOperationException("unexpected Lifestream.ExecuteCommand call: " + sameCall.Name);
    Console.WriteLine("ok - same-world click calls Lifestream.ExecuteCommand('tp 伊尔美格')");

    ipcActions.Clear();
    ((Stub)(object)condition).Custom = (m, _) => m.Name == "Any" ? (true, (object?)true) : (false, null);
    var dutyArgs = new object?[] { "神意之地", "神意之地", "伊尔美格", null };
    if ((bool)tryTravel.Invoke(lifestream, dutyArgs)! || ipcActions.Count != 0 ||
        dutyArgs[3] is not string dutyMessage || !dutyMessage.Contains("副本中"))
        throw new InvalidOperationException("in-duty travel guard failed");
    ((Stub)(object)condition).Custom = null;
    Console.WriteLine("ok - actual in-duty condition disables left-click Lifestream travel");

    var travel = pluginType.GetProperty("Travel", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)
                 ?? throw new InvalidOperationException("Plugin.Travel was not initialized");
    var travelTo = travel.GetType().GetMethod("TravelTo")!;
    var travelTargetType = travelTo.GetParameters()[1].ParameterType;
    object MakeTravelTarget(string world, uint worldId, string territory, uint territoryTypeId, uint mapId, float x, float y)
        => Activator.CreateInstance(travelTargetType, new object?[] { territoryTypeId, mapId, x, y, worldId, world, territory })!;

    ipcActions.Clear();
    ipcFuncResults["Divination.AetheryteLinkInChat_Teleport"] = true;
    var sameWorldTarget = MakeTravelTarget("神意之地", 1081u, "伊尔美格", 816u, 494u, 20.1f, 15.2f);
    var travelArgs = new object?[] { "神意之地", sameWorldTarget, null };
    if (!(bool)travelTo.Invoke(travel, travelArgs)!)
        throw new InvalidOperationException("same-world TravelTo failed");
    var alicCall = ipcActions.LastOrDefault(a => a.Name == "Divination.AetheryteLinkInChat_Teleport");
    if (alicCall.Name is null || alicCall.Args is not { Length: 1 } alicIpcArgs)
        throw new InvalidOperationException("AetheryteLinkInChat teleport was not called");
    var payload = alicIpcArgs[0]!;
    var payloadType = payload.GetType();
    var coords = (System.Numerics.Vector2)payloadType.GetProperty("Coordinates")!.GetValue(payload)!;
    if ((uint)payloadType.GetProperty("TerritoryTypeId")!.GetValue(payload)! != 816u ||
        (uint)payloadType.GetProperty("MapId")!.GetValue(payload)! != 494u ||
        (uint?)payloadType.GetProperty("WorldId")!.GetValue(payload) != 1081u ||
        coords != new System.Numerics.Vector2(20.1f, 15.2f))
        throw new InvalidOperationException("unexpected AetheryteLinkInChat payload");
    Console.WriteLine("ok - same-world click sends latest coordinates to AetheryteLinkInChat for nearest-aetheryte teleport");

    ipcActions.Clear();
    var crossWorldTarget = MakeTravelTarget("海猫茶屋", 1177u, "伊尔美格", 816u, 494u, 20.1f, 15.2f);
    var crossTravelArgs = new object?[] { "神意之地", crossWorldTarget, null };
    if (!(bool)travelTo.Invoke(travel, crossTravelArgs)!)
        throw new InvalidOperationException("cross-world TravelTo failed");
    var pendingCall = ipcActions.LastOrDefault(a => a.Name == "Lifestream.TPAndChangeWorld");
    if (pendingCall.Name is null || pendingCall.Args is not { Length: 7 } pendingIpcArgs ||
        (string?)pendingIpcArgs[0] != "海猫茶屋" || (bool?)pendingIpcArgs[1] != false ||
        pendingIpcArgs[2] is not null || (bool?)pendingIpcArgs[3] != true ||
        pendingIpcArgs[4] is not null || (bool?)pendingIpcArgs[5] != true || pendingIpcArgs[6] is not null)
        throw new InvalidOperationException("unexpected cross-world world-visit IPC");
    if (ipcActions.Any(a => a.Name == "Divination.AetheryteLinkInChat_Teleport"))
        throw new InvalidOperationException("nearest-aetheryte teleport fired before arriving in the target world");
    if (!(bool)travel.GetType().GetProperty("HasPending")!.GetValue(travel)!)
        throw new InvalidOperationException("world change was not queued for arrival teleport");
    Console.WriteLine("ok - cross-world click changes world via Lifestream, waits for arrival, then queues AetheryteLinkInChat");

    // Labyrinthos follow-up: AetheryteLinkInChat's old-Sharlayan leg stops because its
    // "Hall of Artifice (Labyrinthos)" aethernet node is invisible. After the ALIC request
    // lands in Old Sharlayan, we must send Lifestream the aethernet command ourselves.
    var previousPlayerCustom = ((Stub)(object)playerState).Custom;
    var previousClientCustom = ((Stub)(object)clientState).Custom;
    ((Stub)(object)playerState).Custom = (method, _) =>
        method.Name == "get_IsLoaded" ? (true, (object?)true) : (false, null);
    ((Stub)(object)clientState).Custom = (method, _) =>
        method.Name == "get_TerritoryType" ? (true, (object?)962u) : (false, null);
    travel.GetType().GetField("labyrinthosAethernetName", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(travel, "测试水晶");
    ipcActions.Clear();
    var labyrinthosTarget = MakeTravelTarget("神意之地", 1081u, "迷津", 956u, 695u, 20.1f, 15.2f);
    var labyrinthosArgs = new object?[] { "神意之地", labyrinthosTarget, null };
    if (!(bool)travelTo.Invoke(travel, labyrinthosArgs)!)
        throw new InvalidOperationException("Labyrinthos TravelTo failed");
    travel.GetType().GetField("labyrinthosCommandAt", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(travel, DateTime.UtcNow.AddSeconds(-1));
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    var labyrinthosCall = ipcActions.LastOrDefault(a => a.Name == "Lifestream.ExecuteCommand");
    if (labyrinthosCall.Name is null || labyrinthosCall.Args is not { Length: 1 } labyrinthosCommandArgs ||
        (string?)labyrinthosCommandArgs[0] != "li 测试水晶")
        throw new InvalidOperationException("Labyrinthos follow-up aethernet command was not sent: " + labyrinthosCall.Name);
    Console.WriteLine("ok - Labyrinthos Old Sharlayan leg sends the missing Lifestream aethernet follow-up");
    ((Stub)(object)playerState).Custom = previousPlayerCustom;
    ((Stub)(object)clientState).Custom = previousClientCustom;

    // Navex linkage: when "寻路到附近" is enabled, a successful same-world teleport
    // only arms the follow-up. Once the between-areas transition finishes, the service
    // uses A (>= 40 m nearby safe point) when no fixed B point exists, then after arrival
    // makes one small XYZ micro-adjust that avoids players and does not get closer to S.
    var navexConfig = pluginType.GetProperty("Config")!.GetValue(plugin)!;
    var pathToNearbyProperty = navexConfig.GetType().GetProperty("HuntNavexPathToNearbyEnabled")!;
    var oldPathToNearby = (bool)pathToNearbyProperty.GetValue(navexConfig)!;
    pathToNearbyProperty.SetValue(navexConfig, true);
    var navexService = travel.GetType().GetField("navex", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(travel)!;
    var navexMountedForTest = false;
    var navexMountRouletteCalls = 0;
    navexService.GetType().GetField("isMounted", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(navexService, new Func<bool>(() => navexMountedForTest));
    navexService.GetType().GetField("useMountRoulette", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(navexService, new Func<bool>(() =>
        {
            navexMountRouletteCalls++;
            return true;
        }));

    var oldObjectTableCustom = ((Stub)(object)objectTable).Custom;
    var oldPlayerStateCustomForNavex = ((Stub)(object)playerState).Custom;
    var oldClientStateCustomForNavex = ((Stub)(object)clientState).Custom;
    var oldConditionCustomForNavex = ((Stub)(object)condition).Custom;
    var navexLocalPlayer = Stub.Create<IPlayerCharacter>();
    var navexPlayerPosition = new System.Numerics.Vector3(50f, 10f, 50f);
    ((Stub)(object)navexLocalPlayer).Custom = (method, _) => method.Name switch
    {
        "get_Position" => (true, (object?)navexPlayerPosition),
        "get_GameObjectId" => (true, (object?)1UL),
        _ => (false, null),
    };
    var navexPlayerObjects = new List<IBattleChara>();
    ((Stub)(object)objectTable).Custom = (method, _) => method.Name switch
    {
        "get_LocalPlayer" => (true, (object?)navexLocalPlayer),
        "get_PlayerObjects" => (true, (object?)navexPlayerObjects),
        _ => (false, null),
    };
    var betweenAreas = false;
    ((Stub)(object)condition).Custom = (method, _) =>
        method.Name == "Any" ? (true, (object?)betweenAreas) : (false, null);
    ((Stub)(object)playerState).Custom = (method, _) =>
        method.Name == "get_IsLoaded" ? (true, (object?)true) : (false, null);
    ((Stub)(object)clientState).Custom = (method, _) =>
        method.Name == "get_TerritoryType" ? (true, (object?)816u) : (false, null);

    ulong navexCurrentPlan = 0;
    var navexDestination = new System.Numerics.Vector3();
    var navexReadyForTest = true;
    ipcFuncHandlers["Navex.Nav.IsReady"] = _ => navexReadyForTest;
    ipcFuncHandlers["Navex.Query.Ground.NearestPoint"] = args => args![0];
    ipcFuncHandlers["Navex.Move.To"] = args =>
    {
        navexDestination = (System.Numerics.Vector3)args![0]!;
        navexCurrentPlan = 42UL;
        return 42UL;
    };
    ipcFuncHandlers["Navex.Move.CurrentPlanID"] = _ => navexCurrentPlan;
    ipcFuncResults["Divination.AetheryteLinkInChat_Teleport"] = true;

    var navexTarget = MakeTravelTarget("神意之地", 1081u, "伊尔美格", 816u, 494u, 20.1f, 15.2f);
    var navexTargetType = navexTarget.GetType();
    navexTargetType.GetProperty("WorldX")!.SetValue(navexTarget, 100f);
    navexTargetType.GetProperty("WorldY")!.SetValue(navexTarget, 10f);
    navexTargetType.GetProperty("WorldZ")!.SetValue(navexTarget, 100f);
    navexTargetType.GetProperty("Rank")!.SetValue(navexTarget, "S");

    ipcActions.Clear();
    var navexTravelArgs = new object?[] { "神意之地", navexTarget, null };
    if (!(bool)travelTo.Invoke(travel, navexTravelArgs)!)
        throw new InvalidOperationException("Navex-enabled same-world TravelTo failed");
    betweenAreas = true;
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    if (ipcActions.Any(a => a.Name == "Navex.Move.To"))
        throw new InvalidOperationException("Navex move started before the teleport transition finished");
    betweenAreas = false;
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    if (navexMountRouletteCalls != 0 || ipcActions.Any(a => a.Name == "Navex.Move.To"))
        throw new InvalidOperationException("Navex sent a mount action before the post-load settle delay");
    Thread.Sleep(850);
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    if (navexMountRouletteCalls != 1 || ipcActions.Any(a => a.Name == "Navex.Move.To"))
        throw new InvalidOperationException("Navex did not request the random mount before moving after teleport");
    Thread.Sleep(950);
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    if (navexMountRouletteCalls != 2 || ipcActions.Any(a => a.Name == "Navex.Move.To"))
        throw new InvalidOperationException("Navex did not retry Mount Roulette while still unmounted");
    Console.WriteLine("ok - after teleport loading finishes Navex retries random mount before any movement");
    navexMountedForTest = true;
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    var navexMoveCall = ipcActions.LastOrDefault(a => a.Name == "Navex.Move.To");
    if (navexMoveCall.Name is null || navexMoveCall.Args is not { Length: 3 } navexMoveArgs ||
        (int)navexMoveArgs[1]! != 0 || MathF.Abs((float)navexMoveArgs[2]!) > 2f)
        throw new InvalidOperationException("Navex.Move.To was not called in Hybrid mode after arrival");
    if (System.Numerics.Vector3.Distance(navexDestination, new System.Numerics.Vector3(100f, 10f, 100f)) < 40f)
        throw new InvalidOperationException("Navex destination was closer than 40 m to the S-rank");
    var initialNearbyDestination = navexDestination;
    Console.WriteLine("ok - Navex first walks to the >= 40 m nearby point only after teleport arrival");

    ipcActions.Clear();
    navexCurrentPlan = 0;
    navexPlayerPosition = navexDestination;
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    if (!ipcActions.Any(a => a.Name == "Navex.Plan.Release") ||
        !ipcActions.Any(a => a.Name == "Navex.Move.Stop"))
        throw new InvalidOperationException("Navex plan was not released after arriving");
    if ((bool)navexService.GetType().GetProperty("HasActiveNavigation")!.GetValue(navexService)!)
        throw new InvalidOperationException("Navex navigation did not clear after arrival");
    Console.WriteLine("ok - Navex releases the A/B point plan after arriving, then starts the XYZ micro-adjust phase");

    var navexOtherId = 2UL;
    foreach (var densePosition in new[]
             {
                 new System.Numerics.Vector3(160f, 10f, 100f),
                 new System.Numerics.Vector3(161f, 10f, 100f),
                 new System.Numerics.Vector3(161f, 10f, 101f),
                 new System.Numerics.Vector3(162f, 10f, 99f),
             })
    {
        var positionCopy = densePosition;
        var battleCharacter = Stub.Create<IBattleChara>();
        var battleCharacterId = navexOtherId++;
        ((Stub)(object)battleCharacter).Custom = (method, _) => method.Name switch
        {
            "get_Position" => (true, (object?)positionCopy),
            "get_GameObjectId" => (true, (object?)battleCharacterId),
            _ => (false, null),
        };
        navexPlayerObjects.Add(battleCharacter);
    }

    Thread.Sleep(650);
    ipcActions.Clear();
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    var microMoveCall = ipcActions.LastOrDefault(a => a.Name == "Navex.Move.To");
    if (microMoveCall.Name is null || microMoveCall.Args is not { Length: 3 } microMoveArgs)
        throw new InvalidOperationException("Navex did not start the XYZ micro-adjust after arriving at A");
    var microDestination = (System.Numerics.Vector3)microMoveArgs[0]!;
    var initialNearbyDistance = System.Numerics.Vector3.Distance(initialNearbyDestination,
        new System.Numerics.Vector3(100f, 10f, 100f));
    if (System.Numerics.Vector3.Distance(microDestination, initialNearbyDestination) <= 1f ||
        System.Numerics.Vector3.Distance(microDestination, new System.Numerics.Vector3(100f, 10f, 100f)) + 0.01f < initialNearbyDistance ||
        navexPlayerObjects.Any(p => System.Numerics.Vector3.Distance(microDestination, p.Position) < 1f))
        throw new InvalidOperationException("XYZ micro-adjust overlapped a player or reduced the distance from S");
    Console.WriteLine("ok - only after arriving at A does Navex make a small XYZ micro-adjust (no overlap, no distance loss)");

    navexCurrentPlan = 0;
    navexPlayerPosition = microDestination;
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    Thread.Sleep(650);
    ipcActions.Clear();
    travel.GetType().GetMethod("Update")!.Invoke(travel, null);
    if (ipcActions.Any(a => a.Name == "Navex.Move.To"))
        throw new InvalidOperationException("Navex moved again after completing the one-shot XYZ micro-adjust");
    if (navexService.GetType().GetField("pending", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(navexService) is not null)
        throw new InvalidOperationException("Navex pending state was not cleared after the micro-adjust arrived");
    Console.WriteLine("ok - after reaching the XYZ micro-adjust point Navex stops and clears its pending state");

    pathToNearbyProperty.SetValue(navexConfig, oldPathToNearby);
    ((Stub)(object)objectTable).Custom = oldObjectTableCustom;
    ((Stub)(object)playerState).Custom = oldPlayerStateCustomForNavex;
    ((Stub)(object)clientState).Custom = oldClientStateCustomForNavex;
    ((Stub)(object)condition).Custom = oldConditionCustomForNavex;
    foreach (var navexIpcName in new[]
             {
                 "Navex.Nav.IsReady", "Navex.Query.Ground.NearestPoint", "Navex.Move.To",
                 "Navex.Move.CurrentPlanID",
             })
        ipcFuncHandlers.Remove(navexIpcName);

    var report = Path.Combine(configurationDirectory, "load-report.txt");
    if (!File.Exists(report)) throw new InvalidOperationException("load-report.txt was not written");
    Console.WriteLine("ok - load-report.txt written");

    if (liveCheck)
    {
        var live = pluginType.GetProperty("Live")!.GetValue(plugin)!;
        var getStatus = live.GetType().GetMethod("GetStatus")!;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        string state = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            if (frameworkUpdateHandler is not null)
                frameworkUpdateHandler.DynamicInvoke(framework);
            var status = getStatus.Invoke(live, null)!;
            state = status.GetType().GetProperty("State")!.GetValue(status)!.ToString()!;
            if (state == "Online")
            {
                if (frameworkUpdateHandler is not null)
                    frameworkUpdateHandler.DynamicInvoke(framework);
                break;
            }
            Thread.Sleep(250);
        }
        var finalStatus = getStatus.Invoke(live, null)!;
        Console.WriteLine("live status: " + finalStatus.GetType().GetProperty("Message")!.GetValue(finalStatus));
        if (state != "Online") throw new InvalidOperationException("live Garland Nest fetch did not become Online");
        Console.WriteLine("ok - live Garland Nest fetch completed and was applied via Framework.Update");
        var activeCount = 0;
        foreach (var hunt in (System.Collections.IEnumerable)hunts)
        {
            if ((bool)hunt.GetType().GetProperty("Active")!.GetValue(hunt)!)
                activeCount++;
        }
        Console.WriteLine($"ok - live snapshot applied to the 47-entry controller: {activeCount} active S type(s)");

        var getSsHistory = live.GetType().GetMethod("GetSsHistory")!;
        var historyDeadline = DateTime.UtcNow.AddSeconds(35);
        var historyCount = 0;
        while (DateTime.UtcNow < historyDeadline)
        {
            var history = (System.Collections.ICollection)getSsHistory.Invoke(live, null)!;
            historyCount = history.Count;
            if (historyCount > 0) break;
            Thread.Sleep(250);
        }
        if (historyCount == 0) throw new InvalidOperationException("SS / SSMinion history did not load");
        Console.WriteLine($"ok - SS / SSMinion history loaded: {historyCount} recent rows for the SS view");

        var seededField = live.GetType().GetField("killHistorySeeded", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var seenField = live.GetType().GetField("seenKilledObservationIds", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var killDeadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < killDeadline && !(bool)seededField.GetValue(live)!)
            Thread.Sleep(250);
        if (!(bool)seededField.GetValue(live)!) throw new InvalidOperationException("kill history baseline did not load");
        var seen = seenField.GetValue(live)!;
        var seenCount = (int)seen.GetType().GetProperty("Count")!.GetValue(seen)!;
        if (seenCount == 0) throw new InvalidOperationException("kill history baseline contained no killed observations");
        Console.WriteLine($"ok - all-rank kill history baseline loaded: {seenCount} killed observations seen");
    }

}
catch (Exception ex)
{
    Console.WriteLine("FAIL - " + (ex is TargetInvocationException tie ? tie.InnerException ?? ex : ex));
    return 1;
}
finally
{
    if (plugin is not null)
        pluginType.GetMethod("Dispose")!.Invoke(plugin, null);
}
try { Directory.Delete(configurationDirectory, true); } catch { }
Console.WriteLine("LOAD HARNESS OK");
return 0;

internal class Stub : DispatchProxy
{
    public Func<MethodInfo, object?[]?, (bool Handled, object? Value)>? Custom { get; set; }
    public static T Create<T>() where T : class => (T)Create(typeof(T));
    public static object Create(Type interfaceType)
    {
        var method = typeof(DispatchProxy).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == nameof(DispatchProxy.Create) && m.IsGenericMethodDefinition);
        return method.MakeGenericMethod(interfaceType, typeof(Stub)).Invoke(null, null)!;
    }
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null) return null;
        if (this.Custom is not null)
        {
            var (handled, value) = this.Custom(targetMethod, args);
            if (handled) return value;
        }
        var rt = targetMethod.ReturnType;
        if (rt == typeof(void)) return null;
        if (rt.IsValueType) return Activator.CreateInstance(rt);
        if (rt.IsInterface) return Create(rt);
        return null;
    }
}
