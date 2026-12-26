using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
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
/// Geometry for the nearby safe point (A) and the final XYZ micro-adjust. A is always
/// at least 40 m from the S-rank. It prefers an empty spot but, when the hunt crowd
/// covers the whole ring, still accepts a valid >=40 m point and relies on the
/// post-arrival micro-adjust: that final step avoids all other players and never
/// decreases the distance to the S-rank.
/// </summary>
public static class HuntNavexPositioning
{
    public const float RequiredDistanceFromS = 40f;
    public const float MinPlayerSeparation = 1f;
    public const float NearbyDistance = 45f;
    private const float GoldenAngle = 2.3999632f;
    private const float MaxGroundSnapShift = 3f;

    public static bool IsValidWorldPosition(Vector3 position) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z) &&
        position.LengthSquared() > 0.25f;

    public static Vector3? ChooseSimpleSafeSpot(Vector3 sRank, Vector3 player, IReadOnlyList<Vector3> players,
        Func<Vector3, Vector3?> snapGround)
    {
        var direction = new Vector2(player.X - sRank.X, player.Z - sRank.Z);
        if (direction.LengthSquared() < 0.25f) direction = Vector2.UnitX;
        direction = Vector2.Normalize(direction);
        var baseAngle = MathF.Atan2(direction.Y, direction.X);
        Vector3? crowdedFallback = null;
        var bestClearance = -1f;

        bool TryCandidate(float radius, float angleOffset, out Vector3? clearPoint)
        {
            clearPoint = null;
            var angle = baseAngle + angleOffset;
            var rawX = sRank.X + MathF.Cos(angle) * radius;
            var rawZ = sRank.Z + MathF.Sin(angle) * radius;
            // The player's Y is the aetheryte/arrival altitude and may be on a completely
            // different cliff layer in a vertical map. Seed the ground query from the S
            // rank's own Y; otherwise every candidate can return null even though the XZ
            // ring is valid. Fall back to the player's altitude for partial world data.
            var ground = snapGround(new Vector3(rawX, sRank.Y, rawZ));
            if (ground is null && MathF.Abs(player.Y - sRank.Y) > 0.01f)
                ground = snapGround(new Vector3(rawX, player.Y, rawZ));
            if (ground is not { } point) return false;
            if (Vector3.Distance(point, sRank) < RequiredDistanceFromS) return false;
            if (IsValidLandingPoint(point, sRank, players))
            {
                clearPoint = point;
                return true;
            }

            // A crowd may cover every candidate. A is only the "get near first" leg:
            // accept the roomiest >=40 m point and let ChooseMicroAdjustedSpot find the
            // final non-overlapping spot after arrival.
            var clearance = players.Count == 0
                ? float.MaxValue
                : players.Min(other => Vector3.Distance(point, other));
            if (clearance > bestClearance)
            {
                bestClearance = clearance;
                crowdedFallback = point;
            }
            return false;
        }

        foreach (var radius in new[] { NearbyDistance, 52f, 60f, 70f })
        {
            foreach (var angleOffset in new[] { 0f, 0.45f, -0.45f, 0.9f, -0.9f, 1.57f, -1.57f })
            {
                if (TryCandidate(radius, angleOffset, out var clearPoint)) return clearPoint;
            }
        }
        if (crowdedFallback is not null) return crowdedFallback;

        // If the normal ring had no ground at all (cliffs / map edges), probe a full
        // circle a little wider before giving up.
        for (var i = 0; i < 24; i++)
        {
            foreach (var radius in new[] { 43f, 48f, 55f, 65f, 75f, 85f, 95f, 105f })
            {
                if (TryCandidate(radius, i * MathF.Tau / 24f, out var clearPoint)) return clearPoint;
            }
        }
        if (crowdedFallback is not null) return crowdedFallback;
        return null;
    }

    /// <summary>
    /// Pick a small deterministic XYZ offset around the A/B arrival point. The snapped
    /// point must not overlap other players and must keep (or increase) the distance
    /// to the S-rank relative to both the chosen A/B point and the current position.
    /// </summary>
    public static Vector3? ChooseMicroAdjustedSpot(Vector3 currentPosition, Vector3 basePoint, Vector3 sRank,
        IReadOnlyList<Vector3> players, Func<Vector3, Vector3?> snapGround, out string detail)
    {
        detail = string.Empty;
        var referenceDistance = MathF.Max(Vector3.Distance(basePoint, sRank),
            Vector3.Distance(currentPosition, sRank));
        var phase = MathF.Abs(currentPosition.X * 0.618f + currentPosition.Z * 0.414f +
                              basePoint.X * 0.137f + basePoint.Z * 0.293f) % 1f * MathF.Tau;
        for (var i = 0; i < 24; i++)
        {
            var angle = phase + i * GoldenAngle;
            var radius = 1.6f + (i % 4) * 0.35f;
            var yOffset = ((i % 5) - 2) * 0.12f;
            var candidate = new Vector3(
                currentPosition.X + MathF.Cos(angle) * radius,
                currentPosition.Y + yOffset,
                currentPosition.Z + MathF.Sin(angle) * radius);
            var ground = snapGround(candidate);
            if (ground is not { } point) continue;
            if (Vector3.Distance(point, candidate) > MaxGroundSnapShift) continue;
            var distanceFromS = Vector3.Distance(point, sRank);
            if (distanceFromS + 0.01f < referenceDistance) continue;
            if (players.Any(player => Vector3.Distance(point, player) < MinPlayerSeparation)) continue;

            detail = $"XYZ 微调约 {Vector3.Distance(currentPosition, point):0.0} 米" +
                     $"（距 S 怪 {distanceFromS:0.0} 米，距离不减小、不与玩家重叠）";
            return point;
        }

        detail = "没有找到既与其他玩家不重叠、又不减小与 S 怪距离的可落地 XYZ 偏移点";
        return null;
    }

    public static bool IsValidLandingPoint(Vector3 point, Vector3 sRank, IReadOnlyList<Vector3> players)
    {
        if (Vector3.Distance(point, sRank) < RequiredDistanceFromS) return false;
        foreach (var player in players)
            if (Vector3.Distance(point, player) < MinPlayerSeparation) return false;
        return true;
    }
}

/// <summary>
/// Runs after cross-world travel / aetheryte teleport. Once the target territory is ready,
/// it first flies to B (the player-saved fixed waiting point for the nearest matching
/// S / SS / SSMinion spawn point) when one exists, otherwise to A (a nearby safe point at
/// least 40 m from the target). With the "ignore fixed points" switch it always uses A.
/// After arriving at A/B it performs one small XYZ offset move that neither overlaps
/// players nor reduces the distance to the target.
/// </summary>
public sealed class HuntNavexService
{
    private static readonly Vector3 GroundQueryHalfExtents = new(2.5f, 4f, 2.5f);
    private const float MoveTolerance = 1f;
    private const float ArrivalCheckDistance = 2.5f;
    private const float MicroMoveEpsilon = 0.25f;
    private static readonly TimeSpan ArrivalSettleDelay = TimeSpan.FromMilliseconds(600);

    private readonly NavexIpc ipc;
    private readonly IObjectTable objectTable;
    private readonly HuntWaitPointService waitPoints;
    private readonly Configuration config;
    private readonly IPluginLog log;
    private Func<bool> isMounted;
    private Func<bool> useMountRoulette;
    private DateTime mountPhaseStartedAt = DateTime.MinValue;
    private DateTime nextMountActionAt = DateTime.MinValue;
    private int mountAttempts;
    private bool mountGaveUpLogged;
    private HuntTravelTarget? pending;
    private DateTime pendingSince;
    private DateTime pendingAttemptAt;
    private bool transitionObserved;
    private Vector3? startPosition;
    private int phaseAttempts;
    private int startedMoves;
    private bool baseIsFixedPoint;
    private Vector3 basePoint;
    private ulong activePlanId;
    private Vector3 activeDestination;
    private DateTime activePlanSince;

    public HuntNavexService(NavexIpc ipc, IObjectTable objectTable, HuntWaitPointService waitPoints,
        Configuration config, IPluginLog log, Func<bool>? isMounted = null, Func<bool>? useMountRoulette = null)
    {
        this.ipc = ipc;
        this.objectTable = objectTable;
        this.waitPoints = waitPoints;
        this.config = config;
        this.log = log;
        this.isMounted = isMounted ?? (() => Plugin.Condition.Any(ConditionFlag.Mounted));
        this.useMountRoulette = useMountRoulette ?? this.UseMountRoulette;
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
        this.startedMoves = 0;
        this.phaseAttempts = 0;
        this.mountPhaseStartedAt = DateTime.MinValue;
        this.nextMountActionAt = DateTime.MinValue;
        this.mountAttempts = 0;
        this.mountGaveUpLogged = false;
        this.log.Information("[我不是猎神] 到达后将按 S 刷新点点位库选择 B 固定点位或 A 附近安全点位，再进行 XYZ 微调");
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
        this.phaseAttempts = 0;
        this.startedMoves = 0;
        this.mountPhaseStartedAt = DateTime.MinValue;
        this.nextMountActionAt = DateTime.MinValue;
        this.mountAttempts = 0;
        this.mountGaveUpLogged = false;
        this.baseIsFixedPoint = false;
        this.basePoint = default;
        this.pendingAttemptAt = DateTime.MinValue;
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
            if (DateTime.UtcNow - this.pendingSince > TimeSpan.FromMinutes(10))
            {
                this.log.Warning("[我不是猎神] Navex 自动寻路超时，已取消");
                this.Cancel();
                return;
            }

            var territory = Plugin.ClientState.TerritoryType;
            var between = Plugin.Condition.Any(Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas,
                Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51);
            if (this.startedMoves == 0)
            {
                if (territory != target.TerritoryTypeId || between) this.transitionObserved = true;
                if (this.startPosition is { } start && this.TryGetPlayerPosition() is { } current &&
                    Vector3.Distance(start, current) > 20f)
                    this.transitionObserved = true;
                if (!this.transitionObserved || between || territory != target.TerritoryTypeId) return;
            }
            else if (between || territory != target.TerritoryTypeId)
            {
                return;
            }
            if (!this.IsCurrentWorld(target.WorldName)) return;
            if (DateTime.UtcNow < this.pendingAttemptAt) return;
            if (!this.ipc.IsAvailable)
            {
                this.log.Warning("[我不是猎神] 到达后未检测到 Navex，已取消自动寻路");
                this.pending = null;
                return;
            }
            if (this.startedMoves == 0 && !this.EnsureMountedBeforeNavex(DateTime.UtcNow)) return;
            if (!this.ipc.IsReady()) return;

            this.TryStartNextMove(target);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] Navex 到达后寻路流程出错");
        }
    }

    private bool EnsureMountedBeforeNavex(DateTime now)
    {
        if (this.isMounted()) return true;
        if (this.mountPhaseStartedAt == DateTime.MinValue)
        {
            // Give the freshly loaded zone a moment to finish restoring the player before
            // sending Mount Roulette. The first action right after BetweenAreas clears can
            // be accepted by ActionManager but silently discarded by the game.
            this.mountPhaseStartedAt = now;
            this.nextMountActionAt = now.AddMilliseconds(800);
            return false;
        }
        if (IsMountInProgress())
        {
            this.nextMountActionAt = now.AddMilliseconds(300);
            return false;
        }

        if (now - this.mountPhaseStartedAt > TimeSpan.FromSeconds(12))
        {
            if (!this.mountGaveUpLogged)
            {
                this.mountGaveUpLogged = true;
                this.log.Warning("[我不是猎神] 等待随机坐骑超过 12 秒，继续 Navex 寻路（已尝试 {Attempts} 次）",
                    this.mountAttempts);
            }
            return true;
        }

        if (now < this.nextMountActionAt) return false;
        this.mountAttempts++;
        var requested = this.useMountRoulette();
        this.nextMountActionAt = now.AddMilliseconds(900);
        this.log.Information("[我不是猎神] 请求骑乘随机坐骑，第 {Attempt} 次（accepted={Accepted}）",
            this.mountAttempts, requested);
        return false;
    }

    private static bool IsMountInProgress() =>
        Plugin.Condition.Any(ConditionFlag.Mounting, ConditionFlag.Mounting71,
            ConditionFlag.MountOrOrnamentTransition);

    private unsafe bool UseMountRoulette()
    {
        try
        {
            var actionManager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance();
            if (actionManager == null) return false;
            return actionManager->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 9u);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 使用随机坐骑 Action 失败");
            return false;
        }
    }

    private string BaseLabel => this.baseIsFixedPoint ? "固定点位 B" : "附近安全点位 A";

    private void TryStartNextMove(HuntTravelTarget target)
    {
        var localPlayer = this.objectTable.LocalPlayer;
        if (localPlayer is null) return;
        var playerPosition = localPlayer.Position;
        var nearbyPlayers = this.ReadNearbyPlayerPositions(localPlayer);
        this.phaseAttempts++;

        if (this.startedMoves == 0)
        {
            this.TryStartInitialMove(target, playerPosition, nearbyPlayers);
            return;
        }

        if (this.startedMoves == 1)
        {
            this.TryStartMicroMove(target, playerPosition, nearbyPlayers);
            return;
        }

        this.pending = null;
    }

    private void TryStartInitialMove(HuntTravelTarget target, Vector3 playerPosition,
        IReadOnlyList<Vector3> nearbyPlayers)
    {
        // Only S / SS use the spawn-point library. SSMinion / A / B use A only.
        var canUseFixedPoint = !this.config.HuntNavexIgnoreFixedPoints &&
                               HuntWaitPointService.IsFixedPointRank(target.Rank);
        var fixedPoint = canUseFixedPoint ? this.waitPoints.FindFixedPointForTarget(target) : null;
        Vector3? destination;
        string detail;
        if (fixedPoint is not null && HuntNavexPositioning.IsValidWorldPosition(fixedPoint.WorldPosition))
        {
            destination = fixedPoint.WorldPosition;
            detail = $"固定点位 B {fixedPoint.WorldPosition}";
            this.baseIsFixedPoint = true;
        }
        else
        {
            this.baseIsFixedPoint = false;
            destination = HuntNavexPositioning.ChooseSimpleSafeSpot(target.WorldPosition, playerPosition,
                nearbyPlayers, this.SnapGround);
            detail = destination is { } safe
                ? $"附近安全点位 A（距 S 怪 {Vector3.Distance(safe, target.WorldPosition):0.0} 米）"
                : "没有找到距 S 怪 40 米以上的可落地附近安全点位 A";
        }

        if (destination is null)
        {
            this.pendingAttemptAt = DateTime.UtcNow.AddSeconds(1);
            if (this.phaseAttempts >= 5)
            {
                this.log.Warning(
                    "[我不是猎神] {Detail}，已停止尝试 Navex 自动寻路（S 坐标 {S}，玩家坐标 {Player}）",
                    detail, target.WorldPosition, playerPosition);
                this.TryChat("[我不是猎神] 自动寻路未开始：" + detail);
                this.pending = null;
                this.phaseAttempts = 0;
            }
            return;
        }

        var destinationValue = destination.Value;
        if (Vector3.Distance(playerPosition, destinationValue) <= ArrivalCheckDistance)
        {
            this.basePoint = destinationValue;
            this.startedMoves = 1;
            this.phaseAttempts = 0;
            this.pendingAttemptAt = DateTime.UtcNow + ArrivalSettleDelay;
            this.log.Information("[我不是猎神] 已位于{Detail}，稍后执行 XYZ 微调", detail);
            return;
        }

        var planId = this.ipc.MoveTo(destinationValue, MoveTolerance);
        if (planId == 0)
        {
            this.pendingAttemptAt = DateTime.UtcNow.AddSeconds(1);
            if (this.phaseAttempts >= 5)
            {
                this.log.Warning("[我不是猎神] Navex 无法规划到{Detail}的路线，已停止尝试", detail);
                this.TryChat("[我不是猎神] 自动寻路未开始：Navex 无法规划路线");
                this.pending = null;
                this.phaseAttempts = 0;
            }
            return;
        }

        this.basePoint = destinationValue;
        this.activePlanId = planId;
        this.activeDestination = destinationValue;
        this.activePlanSince = DateTime.UtcNow;
        this.startedMoves = 1;
        this.phaseAttempts = 0;
        this.log.Information("[我不是猎神] Navex 前往{Detail}，目标 {Destination}", detail, destinationValue);
        this.TryChat($"[我不是猎神] Navex 前往{detail}");
    }

    private void TryStartMicroMove(HuntTravelTarget target, Vector3 playerPosition,
        IReadOnlyList<Vector3> nearbyPlayers)
    {
        var destination = HuntNavexPositioning.ChooseMicroAdjustedSpot(playerPosition, this.basePoint,
            target.WorldPosition, nearbyPlayers, this.SnapGround, out var detail);
        if (destination is null)
        {
            this.pendingAttemptAt = DateTime.UtcNow.AddSeconds(1);
            if (this.phaseAttempts >= 5)
            {
                this.log.Information("[我不是猎神] {Detail}；停在{Base}", detail, this.BaseLabel);
                this.TryChat($"[我不是猎神] 未找到可用的 XYZ 微调点，停在{this.BaseLabel}");
                this.pending = null;
                this.phaseAttempts = 0;
            }
            return;
        }

        var destinationValue = destination.Value;
        if (Vector3.Distance(playerPosition, destinationValue) <= MicroMoveEpsilon)
        {
            this.log.Information("[我不是猎神] {Detail}，已位于微调点", detail);
            this.TryChat("[我不是猎神] XYZ 微调完成");
            this.pending = null;
            this.phaseAttempts = 0;
            return;
        }

        var planId = this.ipc.MoveTo(destinationValue, MoveTolerance);
        if (planId == 0)
        {
            this.pendingAttemptAt = DateTime.UtcNow.AddSeconds(1);
            if (this.phaseAttempts >= 5)
            {
                this.log.Warning("[我不是猎神] Navex 无法规划 XYZ 微调路线，已停止尝试");
                this.TryChat($"[我不是猎神] 未能开始 XYZ 微调，停在{this.BaseLabel}");
                this.pending = null;
                this.phaseAttempts = 0;
            }
            return;
        }

        this.activePlanId = planId;
        this.activeDestination = destinationValue;
        this.activePlanSince = DateTime.UtcNow;
        this.startedMoves = 2;
        this.phaseAttempts = 0;
        this.log.Information("[我不是猎神] Navex 执行 XYZ 微调：{Detail}，目标 {Destination}", detail, destinationValue);
        this.TryChat($"[我不是猎神] Navex 开始 XYZ 微调：{detail}");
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
            if (this.startedMoves == 1)
            {
                this.log.Information("[我不是猎神] 已到达{Base}：{Destination}", this.BaseLabel, this.activeDestination);
                this.TryChat($"[我不是猎神] 已到达{this.BaseLabel}，开始 XYZ 微调");
            }
            else
            {
                this.log.Information("[我不是猎神] XYZ 微调完成：{Destination}", this.activeDestination);
                this.TryChat("[我不是猎神] XYZ 微调完成，已在安全等待点位");
            }
        }
        else
        {
            this.log.Information("[我不是猎神] Navex 寻路计划已结束但未到达目标点位（状态 {State}，可能被阻挡或手动取消）",
                state?.ToString() ?? "未知");
        }

        this.ipc.StopAndRelease(this.activePlanId);
        this.activePlanId = 0;
        this.phaseAttempts = 0;
        if (!arrived)
        {
            this.pending = null;
            return;
        }

        if (this.startedMoves == 1)
            this.pendingAttemptAt = DateTime.UtcNow + ArrivalSettleDelay;
        else if (this.startedMoves == 2)
            this.pending = null;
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
