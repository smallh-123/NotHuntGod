using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace NotHuntGod;

/// <summary>Thin wrapper around Navex's public Navex.* IPC (1.0.3.0).</summary>
public sealed class NavexIpc
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;
    private ICallGateSubscriber<bool>? ready;
    private ICallGateSubscriber<Vector3, Vector3, Vector3?>? nearestGround;
    private ICallGateSubscriber<Vector3, int, float, ulong>? moveTo;
    private ICallGateSubscriber<ulong>? currentPlanId;
    private ICallGateSubscriber<ulong, (int State, int PathStatus, int CurrentStep, int TotalSteps,
        int CurrentAction, Vector3? Destination, List<Vector3> Waypoints)>? planInfo;
    private ICallGateSubscriber<object>? stop;
    private ICallGateSubscriber<ulong, object>? releasePlan;

    public NavexIpc(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
    }

    public bool IsAvailable
    {
        get
        {
            try
            {
                this.Ensure();
                return this.ready!.HasFunction && this.moveTo!.HasFunction && this.currentPlanId!.HasFunction;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool IsReady()
    {
        try
        {
            this.Ensure();
            return this.ready!.HasFunction && this.ready.InvokeFunc();
        }
        catch
        {
            return false;
        }
    }

    public Vector3? NearestGround(Vector3 point, Vector3 halfExtents)
    {
        try
        {
            this.Ensure();
            return this.nearestGround!.HasFunction
                ? this.nearestGround.InvokeFunc(point, halfExtents)
                : null;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] Navex 地面点位查询失败");
            return null;
        }
    }

    /// <summary>Mode 0 = Hybrid. Returns the Navex plan id, or 0 when no plan was created.</summary>
    public ulong MoveTo(Vector3 destination, float tolerance)
    {
        try
        {
            this.Ensure();
            if (!this.moveTo!.HasFunction) return 0;
            return this.moveTo.InvokeFunc(destination, 0, tolerance);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 调用 Navex.Move.To 失败");
            return 0;
        }
    }

    public ulong CurrentPlanId()
    {
        try
        {
            this.Ensure();
            return this.currentPlanId!.HasFunction ? this.currentPlanId.InvokeFunc() : 0;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 读取 Navex 当前寻路计划失败");
            return 0;
        }
    }

    /// <summary>Navex NavigationPlanState: 5 = Arrived, 8 = PlanFailed, and so on.</summary>
    public int? GetPlanState(ulong planId)
    {
        try
        {
            this.Ensure();
            return this.planInfo!.HasFunction ? this.planInfo.InvokeFunc(planId).State : null;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 读取 Navex 寻路计划状态失败");
            return null;
        }
    }

    public void StopAndRelease(ulong planId)
    {
        try
        {
            this.Ensure();
            if (this.stop?.HasAction == true) this.stop.InvokeAction();
            if (planId != 0 && this.releasePlan?.HasAction == true) this.releasePlan.InvokeAction(planId);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 停止 Navex 寻路失败");
        }
    }

    private void Ensure()
    {
        this.ready ??= this.pluginInterface.GetIpcSubscriber<bool>("Navex.Nav.IsReady");
        this.nearestGround ??= this.pluginInterface.GetIpcSubscriber<Vector3, Vector3, Vector3?>(
            "Navex.Query.Ground.NearestPoint");
        this.moveTo ??= this.pluginInterface.GetIpcSubscriber<Vector3, int, float, ulong>("Navex.Move.To");
        this.currentPlanId ??= this.pluginInterface.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID");
        this.planInfo ??= this.pluginInterface.GetIpcSubscriber<ulong,
            (int State, int PathStatus, int CurrentStep, int TotalSteps, int CurrentAction, Vector3? Destination,
                List<Vector3> Waypoints)>("Navex.Plan.GetInfo");
        this.stop ??= this.pluginInterface.GetIpcSubscriber<object>("Navex.Move.Stop");
        this.releasePlan ??= this.pluginInterface.GetIpcSubscriber<ulong, object>("Navex.Plan.Release");
    }
}

/// <summary>
/// Geometry for the optional "in-map content" landing point. The destination is always
/// at least 60 m from the S-rank. With the crowd option enabled, the densest group of
/// players in the 60–150 m band is picked, one player is used as an anchor, and small
/// deterministic XYZ offsets around that player prevent stacking on the same spot.
/// </summary>
public static class HuntNavexPositioning
{
    public const float RequiredDistanceFromS = 60f;
    public const float CrowdSearchRadius = 150f;
    public const float CrowdClusterRadius = 8f;
    public const float MinPlayerSeparation = 1f;
    public const float NearbyDistance = 65f;
    private const float GoldenAngle = 2.3999632f;

    public static bool IsValidWorldPosition(Vector3 position) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z) &&
        position.LengthSquared() > 0.25f;

    public static Vector3? FindDenseAnchor(Vector3 sRank, IReadOnlyList<Vector3> players)
    {
        var candidates = players.Where(p => IsInCrowdBand(p, sRank)).ToList();
        if (candidates.Count == 0) return null;

        return candidates
            .OrderByDescending(p => candidates.Count(q => Vector3.Distance(p, q) <= CrowdClusterRadius))
            .ThenBy(p => Vector3.Distance(p, sRank))
            .ThenBy(p => p.X)
            .ThenBy(p => p.Z)
            .First();
    }

    public static Vector3? ChooseCrowdSpot(Vector3 sRank, IReadOnlyList<Vector3> players,
        Func<Vector3, Vector3?> snapGround, out string detail)
    {
        detail = string.Empty;
        var anchor = FindDenseAnchor(sRank, players);
        if (anchor is null)
        {
            detail = "S 怪 60–150 米范围内没有可选玩家锚点";
            return null;
        }

        var anchorValue = anchor.Value;
        var phase = MathF.Abs(anchorValue.X * 0.618f + anchorValue.Z * 0.414f) % 1f * MathF.Tau;
        for (var i = 0; i < 24; i++)
        {
            var angle = phase + i * GoldenAngle;
            var radius = 1.6f + (i % 4) * 0.35f;
            var yOffset = ((i % 5) - 2) * 0.12f;
            var candidate = new Vector3(
                anchorValue.X + MathF.Cos(angle) * radius,
                anchorValue.Y + yOffset,
                anchorValue.Z + MathF.Sin(angle) * radius);
            var ground = snapGround(candidate);
            if (ground is { } point && IsValidLandingPoint(point, sRank, players))
            {
                detail = $"以玩家为锚点，XYZ 微调约 {radius:0.0} 米（距 S 怪 {Vector3.Distance(point, sRank):0.0} 米）";
                return point;
            }
        }

        detail = "人群密集点周围没有找到不重叠的可落地偏移点";
        return null;
    }

    public static Vector3? ChooseSimpleSafeSpot(Vector3 sRank, Vector3 player, IReadOnlyList<Vector3> players,
        Func<Vector3, Vector3?> snapGround)
    {
        var direction = new Vector2(player.X - sRank.X, player.Z - sRank.Z);
        if (direction.LengthSquared() < 0.25f) direction = Vector2.UnitX;
        direction = Vector2.Normalize(direction);
        var baseAngle = MathF.Atan2(direction.Y, direction.X);

        foreach (var radius in new[] { NearbyDistance, 72f, 80f, 90f })
        {
            foreach (var angleOffset in new[] { 0f, 0.45f, -0.45f, 0.9f, -0.9f, 1.57f, -1.57f })
            {
                var angle = baseAngle + angleOffset;
                var raw = new Vector3(
                    sRank.X + MathF.Cos(angle) * radius,
                    player.Y,
                    sRank.Z + MathF.Sin(angle) * radius);
                var ground = snapGround(raw);
                if (ground is { } point && IsValidLandingPoint(point, sRank, players))
                    return point;
            }
        }

        return null;
    }

    public static bool IsValidLandingPoint(Vector3 point, Vector3 sRank, IReadOnlyList<Vector3> players)
    {
        if (Vector3.Distance(point, sRank) < RequiredDistanceFromS) return false;
        foreach (var player in players)
            if (Vector3.Distance(point, player) < MinPlayerSeparation) return false;
        return true;
    }

    private static bool IsInCrowdBand(Vector3 point, Vector3 sRank)
    {
        var distance = Vector3.Distance(point, sRank);
        return distance >= RequiredDistanceFromS && distance <= CrowdSearchRadius;
    }
}

/// <summary>
/// Runs after cross-world travel / aetheryte teleport: waits for the target territory
/// to finish loading, selects a Navex landing point, and starts a managed Navex move.
/// The single "寻路到附近" switch also runs the crowd-aware in-map selection. When no
/// usable crowd anchor exists it falls back to a plain safe point at least 60 m from S.
/// </summary>
public sealed class HuntNavexService
{
    private static readonly Vector3 GroundQueryHalfExtents = new(2.5f, 4f, 2.5f);
    private const float MoveTolerance = 1f;
    private const float ArrivalCheckDistance = 2.5f;

    private readonly NavexIpc ipc;
    private readonly IObjectTable objectTable;
    private readonly Configuration config;
    private readonly IPluginLog log;
    private HuntTravelTarget? pending;
    private DateTime pendingSince;
    private DateTime pendingAttemptAt;
    private bool transitionObserved;
    private Vector3? startPosition;
    private int pendingAttempts;
    private ulong activePlanId;
    private Vector3 activeDestination;
    private DateTime activePlanSince;

    public HuntNavexService(NavexIpc ipc, IObjectTable objectTable, Configuration config, IPluginLog log)
    {
        this.ipc = ipc;
        this.objectTable = objectTable;
        this.config = config;
        this.log = log;
    }

    public bool IsAvailable => this.ipc.IsAvailable;
    public bool HasActiveNavigation => this.activePlanId != 0;
    public bool IsEnabled => this.config.HuntNavexPathToNearbyEnabled;

    /// <summary>Schedule Navex after a teleport request. Returns false when unavailable / disabled.</summary>
    public bool ScheduleAfterTeleport(HuntTravelTarget target)
    {
        if (!this.config.HuntNavexPathToNearbyEnabled) return false;
        if (!this.ipc.IsAvailable)
        {
            this.log.Warning("[我不是猎神] 已开启寻路到附近，但未检测到 Navex，无法自动寻路");
            return false;
        }
        if (!HuntNavexPositioning.IsValidWorldPosition(target.WorldPosition))
        {
            this.log.Warning("[我不是猎神] 目击缺少 S 怪世界坐标，无法计算 Navex 安全点位");
            return false;
        }

        this.Cancel();
        this.pending = target;
        this.pendingSince = DateTime.UtcNow;
        this.pendingAttemptAt = this.pendingSince;
        this.transitionObserved = false;
        this.startPosition = this.TryGetPlayerPosition();
        this.pendingAttempts = 0;
        this.log.Information("[我不是猎神] 到达后将用 Navex 寻路到 S 怪附近的安全点位");
        return true;
    }

    public void Cancel()
    {
        if (this.activePlanId != 0)
        {
            this.ipc.StopAndRelease(this.activePlanId);
            this.activePlanId = 0;
        }
        this.pending = null;
        this.transitionObserved = false;
        this.startPosition = null;
        this.pendingAttempts = 0;
    }

    public void Update()
    {
        try
        {
            if (!this.config.HuntNavexPathToNearbyEnabled)
            {
                if (this.activePlanId != 0 || this.pending.HasValue) this.Cancel();
                return;
            }

            if (this.activePlanId != 0)
            {
                this.UpdateActivePlan();
                return;
            }

            if (this.pending is not { } target) return;
            if (!Plugin.PlayerState.IsLoaded) return;
            if (DateTime.UtcNow - this.pendingSince > TimeSpan.FromMinutes(5))
            {
                this.log.Warning("[我不是猎神] 等待传送到达超时，已取消 Navex 自动寻路");
                this.Cancel();
                return;
            }

            var territory = Plugin.ClientState.TerritoryType;
            var between = Plugin.Condition.Any(Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas,
                Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51);
            if (territory != target.TerritoryTypeId || between) this.transitionObserved = true;
            if (this.startPosition is { } start && this.TryGetPlayerPosition() is { } current &&
                Vector3.Distance(start, current) > 20f)
                this.transitionObserved = true;
            if (!this.transitionObserved || between || territory != target.TerritoryTypeId) return;
            if (!this.IsCurrentWorld(target.WorldName)) return;
            if (DateTime.UtcNow < this.pendingAttemptAt) return;
            if (!this.ipc.IsAvailable)
            {
                this.log.Warning("[我不是猎神] 到达后未检测到 Navex，已取消自动寻路");
                this.pending = null;
                return;
            }
            if (!this.ipc.IsReady()) return;

            if (this.TryStartMove(target)) this.pending = null;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] Navex 到达后寻路流程出错");
        }
    }

    private bool TryStartMove(HuntTravelTarget target)
    {
        var localPlayer = this.objectTable.LocalPlayer;
        if (localPlayer is null) return false;
        var playerPosition = localPlayer.Position;
        var nearbyPlayers = this.ReadNearbyPlayerPositions(localPlayer);
        this.pendingAttempts++;

        var destination = HuntNavexPositioning.ChooseCrowdSpot(target.WorldPosition, nearbyPlayers,
            this.SnapGround, out var detail);
        if (destination is null)
        {
            destination = HuntNavexPositioning.ChooseSimpleSafeSpot(target.WorldPosition, playerPosition,
                nearbyPlayers, this.SnapGround);
            detail = destination is { } safe
                ? $"未找到可用人群锚点，改用距 S 怪 {Vector3.Distance(safe, target.WorldPosition):0.0} 米的安全点位"
                : "没有找到距 S 怪 60 米以上、且不与其他玩家重叠的可落地附近点位";
        }

        if (destination is null)
        {
            this.pendingAttemptAt = DateTime.UtcNow.AddSeconds(1);
            if (this.pendingAttempts >= 5)
            {
                this.log.Warning("[我不是猎神] {Detail}，已停止尝试 Navex 自动寻路", detail);
                this.TryChat("[我不是猎神] 自动寻路未开始：" + detail);
                this.pending = null;
            }
            return false;
        }

        var destinationValue = destination.Value;
        if (Vector3.Distance(playerPosition, destinationValue) <= ArrivalCheckDistance)
        {
            this.log.Information("[我不是猎神] 已在 Navex 安全点位附近，无需重复寻路：{Detail}", detail);
            this.pending = null;
            return true;
        }

        var planId = this.ipc.MoveTo(destinationValue, MoveTolerance);
        if (planId == 0)
        {
            this.pendingAttemptAt = DateTime.UtcNow.AddSeconds(1);
            if (this.pendingAttempts >= 5)
            {
                this.log.Warning("[我不是猎神] Navex 无法规划到安全点位的路线，已停止尝试");
                this.TryChat("[我不是猎神] 自动寻路未开始：Navex 无法规划路线");
                this.pending = null;
            }
            return false;
        }

        this.activePlanId = planId;
        this.activeDestination = destinationValue;
        this.activePlanSince = DateTime.UtcNow;
        this.log.Information("[我不是猎神] Navex 已开始寻路：{Detail}，目标 {Destination}", detail, destinationValue);
        this.TryChat($"[我不是猎神] Navex 已开始寻路，{detail}");
        return true;
    }

    private void UpdateActivePlan()
    {
        if (DateTime.UtcNow - this.activePlanSince > TimeSpan.FromMinutes(5))
        {
            this.log.Warning("[我不是猎神] Navex 寻路超过 5 分钟，已停止当前计划");
            this.TryChat("[我不是猎神] Navex 寻路超时，已停止");
            this.Cancel();
            return;
        }

        if (this.ipc.CurrentPlanId() == this.activePlanId) return;

        var state = this.ipc.GetPlanState(this.activePlanId);
        var position = this.TryGetPlayerPosition();
        var arrivedByPosition = position is { } current &&
                                Vector3.Distance(current, this.activeDestination) <= ArrivalCheckDistance;
        var arrived = state == 5 || (state is null or 0 && arrivedByPosition);
        if (arrived)
        {
            this.log.Information("[我不是猎神] Navex 已到达安全点位：{Destination}", this.activeDestination);
            this.TryChat("[我不是猎神] 已到达安全点位");
        }
        else
        {
            this.log.Information("[我不是猎神] Navex 寻路计划已结束但未到达目标点位（状态 {State}，可能被阻挡或手动取消）",
                state?.ToString() ?? "未知");
        }

        this.ipc.StopAndRelease(this.activePlanId);
        this.activePlanId = 0;
    }

    private List<Vector3> ReadNearbyPlayerPositions(IPlayerCharacter localPlayer)
    {
        var positions = new List<Vector3>();
        try
        {
            foreach (var battleCharacter in this.objectTable.PlayerObjects)
            {
                if (battleCharacter.GameObjectId == localPlayer.GameObjectId) continue;
                positions.Add(battleCharacter.Position);
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 读取周围玩家坐标失败");
        }
        return positions;
    }

    private Vector3? SnapGround(Vector3 point) => this.ipc.NearestGround(point, GroundQueryHalfExtents);

    private Vector3? TryGetPlayerPosition()
    {
        try
        {
            return this.objectTable.LocalPlayer?.Position;
        }
        catch
        {
            return null;
        }
    }

    private bool IsCurrentWorld(string targetWorld)
    {
        try
        {
            return string.Equals(Plugin.PlayerState.CurrentWorld.Value.Name.ToString(), targetWorld,
                StringComparison.Ordinal);
        }
        catch
        {
            return true;
        }
    }

    private void TryChat(string message)
    {
        try
        {
            Plugin.ChatGui.Print(message);
        }
        catch
        {
            // chat is optional in the out-of-game harness
        }
    }
}
