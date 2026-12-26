using System.Text.Json;
using NotHuntGod;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("CHECK FAILED: " + message);
    Console.WriteLine("ok - " + message);
}

var root = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? FindRepoRoot();
var dataPath = Path.Combine(root, "plugin", "NotHuntGod", "Data", "hunts.json");
var worldsPath = Path.Combine(root, "plugin", "NotHuntGod", "Data", "worlds.json");
var mobsPath = Path.Combine(root, "plugin", "NotHuntGod", "Data", "mobs.json");
var fixturePath = Path.Combine(root, "plugin", "tests", "fixtures", "live_snapshot_sample.json");

static string FindRepoRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "plugin", "NotHuntGod", "Data", "hunts.json")) &&
                File.Exists(Path.Combine(directory.FullName, "plugin", "tests", "fixtures", "live_snapshot_sample.json")))
                return directory.FullName;
        }
    }

    throw new InvalidOperationException("找不到仓库根目录，请把仓库根目录作为第一个参数传入。");
}

var worlds = WorldCatalog.Load(worldsPath);
Check(worlds.All.Count == 28, "worlds.json has 28 CN worlds");
Check(worlds.TryGet(1081, out var shenyi) && shenyi.Name == "神意之地" && shenyi.Dc == "陆行鸟区", "world 1081 is 神意之地 / 陆行鸟区");
Check(worlds.TryGet("潮风亭", out var chaofeng) && chaofeng.Id == 1170 && chaofeng.Dc == "莫古力区", "潮风亭 maps to 1170 / 莫古力区");

var mobs = MobCatalog.Load(mobsPath);
Check(mobs.All.Count == 207, "mobs.json has the full 207-entry CN hunt catalog");
var mobRankCounts = mobs.All.GroupBy(m => m.Rank).ToDictionary(g => g.Key, g => g.Count());
Check(mobRankCounts.GetValueOrDefault("S") == 47 && mobRankCounts.GetValueOrDefault("A") == 77 &&
      mobRankCounts.GetValueOrDefault("B") == 77 && mobRankCounts.GetValueOrDefault("SS") == 3 &&
      mobRankCounts.GetValueOrDefault("SSMinion") == 3,
    "mob catalog ranks = 47 S + 77 A + 77 B + 3 SS + 3 SSMinion");
Check(mobs.TryGet(8915, out var ss) && ss.Rank == "SS" && ss.Patch == 5 && ss.Name == "得到宽恕的叛乱", "SS rank / version metadata available (得到宽恕的叛乱 · 5.0)");
Check(mobs.TryGet(8916, out var ssMinion) && ssMinion.Rank == "SSMinion", "SSMinion rank metadata available");
Check(mobs.TryGet(13400, out var a7) && a7.Patch == 7, "A-rank row 13400 is a 7.0 row for version filtering");

var controller = new HuntController(dataPath, worlds, mobs, new Configuration());
Check(controller.Hunts.Count == 47, "hunts.json still deserializes to all 47 S ranks");
Check(controller.Hunts.All(h => h.SonarId > 0), "every S rank has a non-zero Sonar rawId");
Check(controller.Hunts.Select(h => h.SonarId).Distinct().Count() == 47, "all 47 Sonar rawIds are unique");
Check(controller.PatchOf(2953) == 2 && controller.PatchOf(13444) == 7, "patch filters map S ranks to 2.0 / 7.0");
Check(controller.Hunts.All(h => !h.Active), "no demo hunts are active before the first live snapshot");
Check(controller.Summarize() == (0, 0, 0, 0, 0, 47, 0), "pre-snapshot summary is 47 idle, zero reachable");
Check(controller.CurrentWorld == "神意之地" && !controller.CurrentWorldFromGame, "pre-login fallback is 神意之地 but marked as not detected");

controller.SetCurrentWorldByName("神意之地");
Check(controller.CurrentWorldFromGame, "SetCurrentWorldByName marks the world as detected");
Check(controller.SetCurrentWorldByName("潮风亭") && controller.CurrentWorldId == 1170, "current world can change with the character");
controller.SetCurrentWorldByName("神意之地");

// Parse the real Garland Nest snapshot fixture (captured from the live endpoint).
var snapshotJson = File.ReadAllText(fixturePath);
var parsed = LiveSnapshotParser.Parse(snapshotJson, worlds, DateTimeOffset.UtcNow);
Check(parsed.Sightings.Count == 87, "real Garland Nest fixture parses all 87 live hunt rows (A/B/S)");
Check(parsed.Sightings.Count(s => s.Rank == "S") == 2, "fixture contains the 2 live S-rank sightings");
Check(parsed.Sightings.Count(s => s.Rank == "A") == 29 && parsed.Sightings.Count(s => s.Rank == "B") == 56, "fixture contains all A/B rows for rank filters");
Check(parsed.Sightings.All(s => s.World is not null), "fixture rows map to a CN world");
Check(parsed.Sightings.Where(s => s.Rank == "S").All(s => s.Source == "sonar"), "S-rank fixture rows keep their Sonar source");
Check(parsed.Sightings.All(s => s.LastUpdatedMs > 0 && s.FirstSeenAtMs > 0), "fixture carries live timestamps");

// Synthetic snapshot at 'now' so thresholds and the four filters can be tested deterministically.
var now = DateTimeOffset.UtcNow;
LiveSighting S(int rawId, int worldId, double ageSeconds, int progress = 100, double firstSeenAge = 120, string instance = "", string rank = "S")
{
    return new LiveSighting
    {
        Id = $"hunt-{rawId}",
        RawId = rawId,
        Type = "hunt",
        Name = mobs.TryGet(rawId, out var mob) ? mob.Name : "test",
        WorldId = worldId,
        WorldName = worlds.All.Single(w => w.Id == worldId).Name,
        TerritoryId = 0,
        TerritoryName = string.Empty,
        Instance = instance,
        X = 15.6f,
        Y = 16.8f,
        Progress = progress,
        LastUpdatedMs = (now - TimeSpan.FromSeconds(ageSeconds)).ToUnixTimeMilliseconds(),
        FirstSeenAtMs = (now - TimeSpan.FromSeconds(firstSeenAge)).ToUnixTimeMilliseconds(),
        IsFinished = false,
        Source = "sonar",
        Rank = rank,
        World = worlds.All.Single(w => w.Id == worldId),
    };
}

var reports = new List<LiveSighting>
{
    S(2953, 1081, 10),                                   // 雷德罗巨蛇 · same world · ready
    S(2954, 1174, 20),                                   // 乌尔伽鲁 · same DC · ready
    S(2955, 1170, 20),                                   // 夺心魔 · other DC · blocked while cross-DC is off
    S(2956, 1044, HuntController.SameFreshSeconds + 1, firstSeenAge: HuntController.SameFreshSeconds + 60), // 千竿口花希达 · same DC but stale
    S(2957, 1081, HuntController.SameFreshSeconds + 1, firstSeenAge: HuntController.SameFreshSeconds + 60), // 虚无探索者 · stale same-world report...
    S(2957, 1174, 20),                                   // ...and fresh same-DC report: primary should prefer the fresh one
    S(2958, 1081, 20, progress: 47, firstSeenAge: 30),   // 布隆特斯 · pulled HP 47% · ready same world
    S(2959, 1186, 20),                                   // 巴拉乌尔 · other DC · blocked while cross-DC is off
    S(13400, 1081, 12, rank: "A"),                       // A rank, patch 7 · only the simplified table
    S(2929, 1174, 16, rank: "B"),                        // B rank, patch 2
};
controller.ApplyLiveSnapshot(new LiveSnapshot(now, now, reports));

Check(controller.Summarize() == (2, 2, 0, 1, 2, 40, 4), "live snapshot: 47 = ready 4 (2 same + 2 cross-server) + wait 1 + blocked 2 + idle 40");
Check(controller.AllLiveSightings.Count == 10, "all 10 live rows (including A/B) are retained for the simplified table");
Check(controller.FindHuntBySonarId(13400) is null, "A/B rows are not injected into the 47-entry S codex");
Check(controller.Hunts.Count(h => h.Active) == 7, "7 S types have live sightings; the other 40 are idle");
Check(controller.Reach(controller.Hunts.Single(h => h.Id == "laideronnette")).Kind == ReachKind.Same, "雷德罗巨蛇 is ready-same");
Check(controller.Reach(controller.Hunts.Single(h => h.Id == "wulgaru")).Kind == ReachKind.Dc, "乌尔伽鲁 is ready-cross-server");
Check(controller.Reach(controller.Hunts.Single(h => h.Id == "thousand-cast-theda")).Kind == ReachKind.Wait, "stale same-DC sighting is wait, not ready");
Check(controller.Reach(controller.Hunts.Single(h => h.Id == "mindflayer")).Kind == ReachKind.Blocked, "other-DC sighting is blocked while cross-DC is off");
var zona = controller.Hunts.Single(h => h.Id == "zona-seeker");
Check(zona.LiveSightings.Count == 2 && zona.World == "沃仙曦染", "multiple sightings: newest fresh same-DC report is chosen as primary");
Check(zona.LiveSightings.Select(s => s.WorldId).SequenceEqual([1174, 1081]), "all sightings are preserved for the detail panel");
Check(controller.Reach(zona).Kind == ReachKind.Dc, "Zona Seeker uses its fresh 沃仙曦染 sighting → ready cross-server");
var brontes = controller.Hunts.Single(h => h.Id == "brontes");
Check(brontes.Active && brontes.Hp == 47, "live 47% HP arrives on the Brontes card");
Check(brontes.World == "神意之地" && brontes.IsNew, "Brontes is same-world and marked new by the fixture age");

// Row-specific reach for the simplified table (not necessarily the chosen primary sighting).
Check(controller.ReachSighting(controller.AllLiveSightings.Single(s => s.RawId == 2953)).Kind == ReachKind.Same, "row reach: 2953 same-world is ready");
Check(controller.ReachSighting(controller.AllLiveSightings.Single(s => s.RawId == 2955)).Kind == ReachKind.Blocked, "row reach: 2955 other-DC is blocked");
Check(controller.ReachSighting(controller.AllLiveSightings.First(s => s.RawId == 2957 && s.WorldId == 1081)).Kind == ReachKind.Wait, "row reach: stale 2957 row is wait even though its other row is ready");

// Simplified-table filter engine: rank / original DC / version / search and combinations.
Check(controller.FilterLiveSightings("all", "all", "all", "").Count == 10, "live filter: all = 10 live rows");
Check(controller.FilterLiveSightings("S", "all", "all", "").Count == 8, "live filter: 等阶 S = 8 rows");
Check(controller.FilterLiveSightings("A", "all", "all", "").Count == 1, "live filter: 等阶 A = 1 row");
Check(controller.FilterLiveSightings("B", "all", "all", "").Count == 1, "live filter: 等阶 B = 1 row");
Check(controller.FilterLiveSightings("SS", "all", "all", "").Count == 0 && controller.FilterLiveSightings("SSMinion", "all", "all", "").Count == 0, "live filter: SS / SS 小怪 return 0 when not present (button exists)");
Check(controller.FilterLiveSightings("all", "陆行鸟区", "all", "").Count == 8, "live filter: 原大区 陆行鸟 = 8 rows");
Check(controller.FilterLiveSightings("all", "莫古力区", "all", "").Count == 1, "live filter: 原大区 莫古力 = 1 row");
Check(controller.FilterLiveSightings("all", "all", "2.0", "").Count == 9, "live filter: 版本 2.0 = 9 rows");
Check(controller.FilterLiveSightings("all", "all", "7.0", "").Count == 1, "live filter: 版本 7.0 = 1 row (the A rank)");
Check(controller.FilterLiveSightings("S", "陆行鸟区", "2.0", "").Count == 6, "live filter: 等阶 S + 陆行鸟 + 2.0 = 6 rows");
Check(controller.FilterLiveSightings("all", "all", "all", "雷德罗").Count == 1, "live filter: search 雷德罗 = 1 row");
Check(controller.FilterLiveSightings("all", "all", "all", "神意之地").Count == 4, "live filter: search server 神意之地 = 4 rows");
Check(controller.FilterLiveSightings("all", "all", "all", "潮风亭").Count == 1, "live filter: search server 潮风亭 = 1 row");
Check(controller.FilterLiveSightings("all", "all", "all", "不存在的怪物 XYZ").Count == 0, "live filter: unknown search returns empty");
Check(controller.FilterLiveSightings("all", "all", "all", "").First().LastUpdatedMs >= controller.FilterLiveSightings("all", "all", "all", "").Last().LastUpdatedMs, "live filter: newest report sorts first");

// Multi-select semantics: OR inside a group, AND across groups. "all" = no constraint.
var none = Array.Empty<string>();
Check(controller.FilterLiveSightings(["S", "A"], none, none, "").Count == 9, "multi filter: 等阶 S+A = 8 S + 1 A = 9 rows");
Check(controller.FilterLiveSightings(["S", "B"], none, none, "").Count == 9, "multi filter: 等阶 S+B = 8 S + 1 B = 9 rows");
Check(controller.FilterLiveSightings(none, ["陆行鸟区", "莫古力区"], none, "").Count == 9, "multi filter: 原大区 陆行鸟+莫古力 = 8 + 1 = 9 rows");
Check(controller.FilterLiveSightings(none, none, ["2.0", "7.0"], "").Count == 10, "multi filter: 版本 2.0+7.0 = 10 rows");
Check(controller.FilterLiveSightings(["S", "A"], ["陆行鸟区", "莫古力区"], ["2.0"], "").Count == 7, "multi filter: (S|A) + (陆行鸟|莫古力) + 2.0 = 7 rows");
Check(controller.FilterLiveSightings(["SS", "SSMinion"], none, none, "").Count == 0, "multi filter: SS+SS 小怪 absent in fixture = 0 rows");
Check(controller.FilterLiveSightings(["S"], none, none, "神意之地").Count == 3, "multi filter: S + search 神意之地 = 3 rows (2953, stale 2957, 2958)");

controller.LiveRanks.Add("S");
controller.LiveRanks.Add("A");
Check(controller.FilterLiveSightings("").Count == 9, "controller multi-select state: 等阶 S+A = 9 rows via current state");
controller.LiveDcs.Add("陆行鸟区");
Check(controller.FilterLiveSightings("").Count == 7, "controller multi-select state: (S|A) AND 陆行鸟 = 7 rows");
controller.LiveVersions.Add("2.0");
controller.LiveVersions.Add("7.0");
Check(controller.FilterLiveSightings("").Count == 7, "controller multi-select state: 2.0|7.0 plus other groups = 7 rows");
controller.LiveRanks.Clear();
controller.LiveDcs.Clear();
controller.LiveVersions.Clear();
Check(controller.FilterLiveSightings("").Count == 10, "clearing multi-select state restores all 10 rows");

var route = controller.BuildRoute(controller.Hunts.Single(h => h.Id == "laideronnette"), controller.Reach(controller.Hunts.Single(h => h.Id == "laideronnette")));
Check(route.Total is null && route.Steps.Count > 0, "route guidance has no invented ETA total");
Check(route.Steps.All(s => s.Seconds is null), "no travel/queue seconds are fabricated in the route");

controller.CrossDcAllowed = true;
Check(controller.Summarize() == (2, 2, 2, 1, 0, 40, 6), "cross-DC on: the 2 other-DC sightings become ready → 6 ready");
Check(controller.ReachSighting(controller.AllLiveSightings.Single(s => s.RawId == 2955)).Kind == ReachKind.Xdc, "row reach responds to cross-DC toggle");
controller.CrossDcAllowed = false;

controller.ApplyLiveSnapshot(new LiveSnapshot(now, now, []));
Check(controller.Summarize() == (0, 0, 0, 0, 0, 47, 0), "an empty live snapshot returns all 47 to idle; no demo rows are injected");
Check(controller.AllLiveSightings.Count == 0 && controller.FilterLiveSightings("all", "all", "all", "").Count == 0, "empty snapshot also empties the simplified live table");

// SS / SSMinion: both are accepted by the snapshot parser and the multi-select rank filters.
var ssReports = new List<LiveSighting>
{
    S(8915, 1177, 10, rank: "SS"),       // 得到宽恕的叛乱
    S(8916, 1177, 15, rank: "SSMinion"), // 得到宽恕的流言
};
var ssJson = JsonSerializer.Serialize(new LiveSnapshotResponse
{
    Type = "snapshot",
    Now = now.ToUnixTimeMilliseconds(),
    Results = ssReports,
});
var parsedSs = LiveSnapshotParser.Parse(ssJson, worlds, now);
Check(parsedSs.Sightings.Count == 2 && parsedSs.Sightings.Any(s => s.Rank == "SS") && parsedSs.Sightings.Any(s => s.Rank == "SSMinion"),
    "snapshot JSON parser accepts SS and SSMinion rows");
controller.TakeAppearedSightings();
controller.ApplyLiveSnapshot(parsedSs);
Check(controller.TakeAppearedSightings().Count == 2,
    "a new snapshot reports both newly appeared SS sightings for possible appearance alerts");
Check(controller.AllLiveSightings.Count == 2 && controller.Summarize() == (0, 0, 0, 0, 0, 47, 0),
    "SS / SSMinion rows stay outside the 47-entry S codex and do not change S summary");
Check(controller.FilterLiveSightings(["SS"], none, none, "").Single().Name == "得到宽恕的叛乱",
    "SS filter returns 得到宽恕的叛乱 from the live rows");
Check(controller.FilterLiveSightings(["SSMinion"], none, none, "").Single().Name == "得到宽恕的流言",
    "SS 小怪 filter returns 得到宽恕的流言 from the live rows");
Check(controller.FilterLiveSightings(["SS", "SSMinion"], none, none, "").Count == 2,
    "multi-select SS + SS 小怪 returns both special rows");
Check(controller.FilterLiveSightings(["S"], none, none, "").Count == 2,
    "S filter now includes SS and SSMinion as S-class rows");
Check(controller.SummarizeSClass() == (0, 0, 0, 0, 2, 47, 0),
    "S-class summary includes the 2 SS rows as blocked (other DC, cross-DC off)");
Check(controller.FilterMiniSightings().Count == 0,
    "compact window omits blocked S-class rows (the 2 SS rows are blocked in this snapshot)");
Check(controller.ReachSighting(controller.AllLiveSightings.Single(s => s.Rank == "SS")).Group == ReachGroup.Blocked,
    "SS row uses the same reach logic as S (blocked in this snapshot)");
controller.TakeVanishedSightings();
controller.ApplyLiveSnapshot(new LiveSnapshot(now, now, []));
Check(controller.TakeVanishedSightings().Count == 2,
    "a new snapshot reports both vanished SS sightings for an immediate achievement-progress refresh");

// Sanity check the raw-id mapping stayed with the right names.
Check(controller.Hunts.Single(h => h.Id == "ihnuxokiy").SonarId == 13444, "Ihnuxokiy maps to Sonar 13444");
Check(controller.Hunts.Single(h => h.Id == "laideronnette").SonarId == 2953, "Laideronnette maps to Sonar 2953");
Check(controller.Hunts.Single(h => h.Id == "zona-seeker").En == "Zona Seeker", "earlier name correction survives");
Check(controller.Hunts.Single(h => h.Id == "aglaope").En == "Aglaope", "earlier Aglaope correction survives");
Check(controller.Hunts.Single(h => h.Id == "ophioneus").En == "Ophioneus", "earlier Ophioneus correction survives");
Check(controller.MapIdOf(8653) == 494u, "Aglaope maps to the Il Mheg map id 494 for the MapLink payload");
Check(controller.MapIdOf(8915) == 495u, "SS 得到宽恕的叛乱 gets a map id after the SS territory metadata fill");

var previousSort = controller.Sort;
controller.Sort = "rankver";
var rankVersionSorted = controller.BuildView().Base;
var expansionOrder = rankVersionSorted.Select(h => Array.IndexOf(HuntController.Expansions, h.Exp)).ToList();
Check(controller.Sort == "rankver" && rankVersionSorted.Count == 47 &&
      expansionOrder.Zip(expansionOrder.Skip(1), (a, b) => a >= b).All(ok => ok),
    "rank/version default sort is selectable and orders the 47 S entries newest expansion first");
controller.Sort = previousSort;

var persistedConfig = new Configuration
{
    LiveRanks = ["S", "A"],
    LiveVersions = ["7.0", "2.0"],
    LiveSearch = "test",
    CodexFilter = "blocked",
    CodexSearch = "codex-test",
    MainViewMode = "codex",
};
var restoredController = new HuntController(dataPath, worlds, mobs, persistedConfig);
Check(restoredController.LiveRanks.SetEquals(["S", "A"]) &&
      restoredController.LiveVersions.SetEquals(["7.0", "2.0"]) &&
      restoredController.LiveSearch == "test" &&
      restoredController.Filter == "blocked" &&
      restoredController.Search == "codex-test" &&
      restoredController.MainViewMode == "codex",
    "filter buttons, search text and main view mode survive a plugin restart from saved configuration");

try
{
    LiveSnapshotParser.Parse("{\"type\":\"snapshot\",\"now\":0,\"results\":[]}", worlds, now);
    Console.WriteLine("ok - empty snapshot parses to zero results");
}
catch (Exception ex)
{
    throw new InvalidOperationException("empty snapshot should parse", ex);
}

{
    var omniSnapshot = OmniHuntJson.ParseSnapshot("""
        {
          "apiVersion": 1, "revision": 42, "serverTime": 1700000000,
          "records": [
            {"worldID":1081,"territoryID":148,"instanceID":0,"nameID":2953,"rank":3,
             "markKind":"s","phase":"Alive","actorID":1234,"posX":1.0,"posY":2.0,"posZ":3.0,
             "currentHP":50,"maxHP":100,"nearbyPlayers":4,"firstSeenAt":1699999900,
             "lastSeenAt":1699999990,"updatedAt":1699999990},
            {"world_id":1081,"territory_id":148,"instance_id":2,"name_id":2936,"rank":2,
             "mark_kind":"a","phase":"Alive","pos_x":4.0,"pos_y":5.0,"pos_z":6.0,
             "current_hp":80,"max_hp":100,"first_seen_at":1699999800,"last_seen_at":1699999991,
             "updated_at":1699999991},
            {"worldID":1081,"territoryID":817,"nameID":8915,"rank":3,"markKind":"ss",
             "phase":"Alive","posX":4.0,"posY":5.0,"posZ":6.0,"currentHP":90,"maxHP":100,
             "firstSeenAt":1699999700,"lastSeenAt":1699999992,"updatedAt":1699999992},
            {"worldID":1081,"territoryID":813,"nameID":8916,"rank":1,"markKind":"ss_minion",
             "phase":"Cooldown","posX":4.0,"posY":5.0,"posZ":6.0,"currentHP":0,"maxHP":100,
             "firstSeenAt":1699999600,"lastSeenAt":1699999980,"killedAt":1699999985,
             "updatedAt":1699999985},
            {"worldID":1081,"territoryID":152,"nameID":2954,"rank":3,"markKind":"s",
             "phase":"Cooldown","updatedAt":1699999970}
          ]
        }
        """);
    Check(omniSnapshot.Available && omniSnapshot.Revision == 42 && omniSnapshot.Records.Count == 5,
        "Omni Hunt IPC snapshot accepts camelCase and snake_case records");
    var omniSightings = omniSnapshot.Records.Select(record =>
            OmniHuntMapping.ToLiveSighting(record, worlds, mobs, (_, _) => new System.Numerics.Vector2(1.5f, 2.5f),
                omniSnapshot.ServerTime))
        .Where(s => s is not null).Cast<LiveSighting>().ToList();
    var omniAlive = omniSightings.Where(s => !s.IsFinished).ToList();
    Check(omniAlive.Count == 3 && omniAlive.All(s => s.Rank is "S" or "A" or "SS"),
        "Omni snapshot maps alive S/A/SS marks into the existing live-sighting model");
    var omniS = omniAlive.Single(s => s.RawId == 2953 && s.Rank == "S");
    Check(omniS.Progress == 50 && omniS.X == 1.5f && omniS.Y == 2.5f && omniS.TerritoryId == 148 &&
          omniS.World?.Id == 1081 && omniS.Instance == "" && omniS.FirstSeenAtMs == 1699999900000 &&
          omniS.WorldX == 1f && omniS.WorldY == 2f && omniS.WorldZ == 3f,
        "Omni snapshot maps HP, world coordinates, first-seen time and instance into LiveSighting");
    Check(!OmniHuntPolicy.IsMissingKillExpired(omniS, DateTimeOffset.FromUnixTimeSeconds(1700000000)) &&
          OmniHuntPolicy.IsMissingKillExpired(omniS, DateTimeOffset.FromUnixTimeSeconds(1700001700)),
        "alive sightings are removed from the list after 30 minutes without kill information");
    var omniKilled = omniSightings.Single(s => s.RawId == 8916);
    Check(omniKilled.Rank == "SSMinion" && omniKilled.IsFinished && omniKilled.EndedReason == "killed" &&
          omniKilled.EndedAtMs == 1699999985000,
        "Omni snapshot keeps finished SS-minion records as recent rows with kill reason");
    var omniEvent = OmniHuntJson.ParseEvent("""
        {"apiVersion":1,"seq":7,"revision":43,"eventKind":"killed","markKind":"s",
         "worldID":1081,"territoryID":152,"instanceID":0,"nameID":2954,"rank":3,
         "phase":"cooldown","killedAt":1700000001,"updatedAt":1700000001}
        """);
    Check(omniEvent.EventKind == "killed" && omniEvent.Seq == 7 && omniEvent.Record.NameId == 2954,
        "Omni Hunt event JSON exposes the killed event and target mark");
}
Console.WriteLine("ok - Omni Hunt IPC snapshot/event models map to the existing live data model");

{
    Check(HuntController.SameFreshSeconds == 300 && HuntController.DcFreshSeconds == 300 &&
          HuntController.XdcFreshSeconds == 300,
        "information-old thresholds are extended to five minutes for same-world and cross-server reports");

    var spawnLibrary = HuntSpawnPointLibrary.Load(
        Path.Combine(root, "plugin", "NotHuntGod", "Data", "s_spawn_points.json"));
    Check(spawnLibrary.TerritoryCount == 47 && spawnLibrary.PointCount == 806,
        "S spawn point library contains 47 open-world maps and 806 S-only spawn points");
    var knownSpawn = spawnLibrary.FindNearest(134, new System.Numerics.Vector2(13.88f, 13.61f));
    Check(knownSpawn is { TerritoryName: "中拉诺西亚", Index: 0 } &&
          spawnLibrary.GetPoints(137).Count == 25 && spawnLibrary.GetPoints(138).Count == 15,
        "spawn library nearest-point lookup and per-map point counts use S-only points");
    var ssLibrary = HuntSpawnPointLibrary.Load(
        Path.Combine(root, "plugin", "NotHuntGod", "Data", "ss_spawn_points.json"));
    Check(ssLibrary.TerritoryCount == 18 && ssLibrary.PointCount == 18,
        "SS spawn point library covers 18 maps / 18 SS spawn points");
    var allSpawnPoints = HuntSpawnPointLibrary.Combine(spawnLibrary, ssLibrary);
    Check(allSpawnPoints.TerritoryCount == 47 && allSpawnPoints.PointCount == 824 &&
          allSpawnPoints.FindNearest(817, new System.Numerics.Vector2(24.5f, 37f), "SS") is
              { Rank: "SS", TerritoryName: "拉凯提卡大森林" } &&
          allSpawnPoints.GetPoints(817, "SSMinion").Count == 0 &&
          HuntWaitPointService.IsFixedPointRank("SS") && !HuntWaitPointService.IsFixedPointRank("SSMinion") &&
          allSpawnPoints.GetPoints(817, "S").Count == 15,
        "combined library keeps S and SS sets separate; SS-minion and A/B are not fixed-point ranks");

    var sPoint = new System.Numerics.Vector3(100f, 10f, 100f);
    var noPlayers = Array.Empty<System.Numerics.Vector3>();
    var simpleSpot = HuntNavexPositioning.ChooseSimpleSafeSpot(sPoint,
        new System.Numerics.Vector3(110f, 10f, 100f), noPlayers, p => p);
    Check(simpleSpot is { } simpleVector && System.Numerics.Vector3.Distance(simpleVector, sPoint) >= 40f,
        "A nearby safe point is at least 40 m from the S-rank");
    var highTarget = new System.Numerics.Vector3(100f, 50f, 100f);
    var highSpot = HuntNavexPositioning.ChooseSimpleSafeSpot(highTarget,
        new System.Numerics.Vector3(110f, 10f, 100f), noPlayers,
        p => MathF.Abs(p.Y - 50f) <= 4.01f ? p : null);
    Check(highSpot is { } highVector && MathF.Abs(highVector.Y - 50f) < 0.01f &&
          System.Numerics.Vector3.Distance(highVector, highTarget) >= 40f,
        "A ground queries use the S-rank's own Y (not the aetheryte arrival altitude) so vertical maps can find a landing point");
    Check(!HuntNavexPositioning.IsValidLandingPoint(sPoint + new System.Numerics.Vector3(39.9f, 0f, 0f),
            sPoint, noPlayers),
        "Navex safety policy rejects landing points closer than 40 m to the S-rank");
    var occupiedSpot = sPoint + new System.Numerics.Vector3(65f, 0f, 0f);
    var crowdedSpot = HuntNavexPositioning.ChooseSimpleSafeSpot(sPoint,
        new System.Numerics.Vector3(110f, 10f, 100f), new[] { occupiedSpot }, _ => occupiedSpot);
    Check(crowdedSpot is { } crowdedVector &&
          System.Numerics.Vector3.Distance(crowdedVector, sPoint) >= 40f &&
          System.Numerics.Vector3.Distance(crowdedVector, occupiedSpot) < 0.01f,
        "A falls back to the roomiest >= 40 m point even when all candidates are crowded, leaving player clearance to the post-arrival micro-adjust");

    var basePoint = sPoint + new System.Numerics.Vector3(0f, 0f, 65f);
    var microSpot = HuntNavexPositioning.ChooseMicroAdjustedSpot(basePoint, basePoint, sPoint, noPlayers,
        p => p, out var microDetail);
    Check(microSpot is { } microVector &&
          System.Numerics.Vector3.Distance(microVector, basePoint) > 0.2f &&
          System.Numerics.Vector3.Distance(microVector, sPoint) >=
          System.Numerics.Vector3.Distance(basePoint, sPoint) &&
          microDetail.Contains("XYZ"),
        "A/B arrival gets a small XYZ micro-adjust that does not reduce distance from S");
    Check(HuntNavexPositioning.ChooseMicroAdjustedSpot(basePoint, basePoint, sPoint,
            new[] { basePoint }, _ => basePoint, out _) is null,
        "XYZ micro-adjust rejects a point that overlaps another player");
    Check(HuntNavexPositioning.ChooseMicroAdjustedSpot(basePoint, basePoint, sPoint,
            noPlayers, _ => sPoint, out _) is null,
        "XYZ micro-adjust rejects a ground snap that would move closer to S");
}
Console.WriteLine("ok - A/B setup plus constrained XYZ micro-adjust geometry passes");

Check(!HuntTravelService.IsCrossWorldArrivalReady("红玉海", "红玉海", true) &&
      !HuntTravelService.IsCrossWorldArrivalReady("神意之地", "红玉海", false) &&
      HuntTravelService.IsCrossWorldArrivalReady("红玉海", "红玉海", false),
    "cross-world arrival waits for the BetweenAreas loading screen to finish before teleport/pathfinding");
Console.WriteLine("ok - post-cross-world navigation is gated on loading-screen completion");

Console.WriteLine("PREFLIGHT OK");
