using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace NotHuntGod;

/// <summary>The destination of a left-click travel: latest reported position and its map identity.</summary>
public readonly record struct HuntTravelTarget(
    uint TerritoryTypeId,
    uint MapId,
    float X,
    float Y,
    uint WorldId,
    string WorldName,
    string TerritoryName)
{
    public float WorldX { get; init; }
    public float WorldY { get; init; }
    public float WorldZ { get; init; }
    public string Rank { get; init; } = string.Empty;
    public bool HasWorldPosition => this.WorldX != 0f || this.WorldY != 0f || this.WorldZ != 0f;
    public Vector3 WorldPosition => new(this.WorldX, this.WorldY, this.WorldZ);
}

/// <summary>
/// Mirrors Divination.AetheryteLinkInChat.IpcModel.TeleportPayload's public properties.
/// Dalamud serializes different subscriber payload types via JSON, so no reference to the
/// AetheryteLinkInChat assembly (and no copy of it) is required.
/// </summary>
public record struct AetheryteLinkTeleportPayload
{
    public uint TerritoryTypeId { get; init; }
    public uint MapId { get; init; }
    public Vector2 Coordinates { get; init; }
    public uint? WorldId { get; init; }
}

/// <summary>Optional bridge to Divination.AetheryteLinkInChat's public IPC (nearest-aetheryte solver).</summary>
public sealed class AetheryteLinkIpc
{
    public const string TeleportIpcName = "Divination.AetheryteLinkInChat_Teleport";
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;
    private ICallGateSubscriber<AetheryteLinkTeleportPayload, bool>? teleport;

    public AetheryteLinkIpc(IDalamudPluginInterface pluginInterface, IPluginLog log)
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
                this.teleport ??= this.pluginInterface.GetIpcSubscriber<AetheryteLinkTeleportPayload, bool>(TeleportIpcName);
                return this.teleport.HasFunction;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool TryTeleport(HuntTravelTarget target, out string message)
    {
        message = string.Empty;
        if (target.TerritoryTypeId == 0 || target.MapId == 0 || target.WorldId == 0)
        {
            message = "缺少地图 / 服务器 ID，无法计算最近以太之晶。";
            return false;
        }

        try
        {
            this.teleport ??= this.pluginInterface.GetIpcSubscriber<AetheryteLinkTeleportPayload, bool>(TeleportIpcName);
            if (!this.teleport.HasFunction)
            {
                message = "未检测到 Divination.AetheryteLinkInChat（需要安装并启用）。";
                return false;
            }

            var payload = new AetheryteLinkTeleportPayload
            {
                TerritoryTypeId = target.TerritoryTypeId,
                MapId = target.MapId,
                Coordinates = new Vector2(target.X, target.Y),
                WorldId = target.WorldId,
            };
            if (!this.teleport.InvokeFunc(payload))
            {
                message = "AetheryteLinkInChat 没有可用的路线（可能当前区域没有可用以太之晶）。";
                return false;
            }

            message = $"已请 AetheryteLinkInChat 传送到 {target.TerritoryName} 离坐标最近的以太之晶";
            return true;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 调用 AetheryteLinkInChat IPC 失败");
            message = "AetheryteLinkInChat 未启用或 IPC 调用失败。";
            return false;
        }
    }
}

/// <summary>
/// Coordinates the two optional plugins: Lifestream changes server via the 7.58 world-visit flow;
/// once the target world is actually active, AetheryteLinkInChat chooses and triggers the nearest
/// aetheryte for the latest report's coordinates. Same-world clicks use AetheryteLinkInChat directly.
/// </summary>
public sealed class HuntTravelService
{
    private readonly LifestreamIpc lifestream;
    private readonly AetheryteLinkIpc aetheryte;
    private readonly HuntNavexService navex;
    private readonly IPluginLog log;
    private HuntTravelTarget? pending;
    private DateTime pendingUntil;
    private const uint LabyrinthosTerritory = 956;
    private const uint OldSharlayanTerritory = 962;
    private HuntTravelTarget? labyrinthosFollowUp;
    private DateTime labyrinthosFollowUpUntil;
    private DateTime labyrinthosCommandAt;
    private bool labyrinthosSeenOldSharlayan;
    private string? labyrinthosAethernetName;

    public HuntTravelService(LifestreamIpc lifestream, AetheryteLinkIpc aetheryte, HuntNavexService navex, IPluginLog log)
    {
        this.lifestream = lifestream;
        this.aetheryte = aetheryte;
        this.navex = navex;
        this.log = log;
    }

    public bool HasPending => this.pending.HasValue;
    public bool NavexAvailable => this.navex.IsAvailable;

    /// <summary>
    /// A cross-world arrival is not actionable until the world name matches AND the
    /// BetweenAreas loading condition has cleared. The world name can flip early during
    /// zoning, so checking it alone starts teleport/pathfinding against a half-loaded map.
    /// </summary>
    public static bool IsCrossWorldArrivalReady(string currentWorld, string targetWorld, bool betweenAreas) =>
        !betweenAreas && string.Equals(currentWorld, targetWorld, StringComparison.Ordinal);

    public bool TravelTo(string currentWorld, HuntTravelTarget target, out string message)
    {
        this.pending = null;
        this.labyrinthosFollowUp = null;
        this.navex.Cancel();
        if (Plugin.IsInDuty())
        {
            message = "当前在副本中，已禁用 Lifestream 传送。";
            return false;
        }

        if (target.TerritoryTypeId == 0 || target.MapId == 0 || target.WorldId == 0)
        {
            message = "该目击缺少地图 / 服务器 ID，无法使用最近以太之晶传送。";
            return false;
        }

        if (string.Equals(currentWorld, target.WorldName, StringComparison.Ordinal))
        {
            if (this.aetheryte.TryTeleport(target, out message))
            {
                this.BeginLabyrinthosFollowUp(target);
                this.ArmNavexAfterTeleport(target, ref message);
                return true;
            }
            // Graceful fallback when AetheryteLinkInChat is not installed: old Lifestream territory teleport.
            if (!this.lifestream.TryTravel(currentWorld, target.WorldName, target.TerritoryName, out message))
                return false;
            this.ArmNavexAfterTeleport(target, ref message);
            return true;
        }

        if (this.aetheryte.IsAvailable)
        {
            if (!this.lifestream.TryChangeWorld(currentWorld, target.WorldName, out message))
                return false;
            this.pending = target;
            this.pendingUntil = DateTime.UtcNow.AddMinutes(5);
            message += $"；抵达后将自动用 AetheryteLinkInChat 传送到 {target.TerritoryName} 离坐标最近的以太之晶";
            if (this.navex.IsEnabled)
                message += "；传送完成后由 Navex 寻路到安全点位";
            return true;
        }

        if (!this.lifestream.TryTravel(currentWorld, target.WorldName, target.TerritoryName, out message))
            return false;
        message += "（未检测到 AetheryteLinkInChat，改用 Lifestream 区域以太之晶传送）";
        this.ArmNavexAfterTeleport(target, ref message);
        return true;
    }

    private void ArmNavexAfterTeleport(HuntTravelTarget target, ref string message)
    {
        if (!this.navex.IsEnabled) return;
        if (this.navex.ScheduleAfterTeleport(target))
        message += "；到达后用 Navex 寻路到距 S 怪 40 米以上的安全点位";
        else
            message += "；自动寻路未安排（需启用 Navex，且目击需有 S 怪世界坐标）";
    }

    public void Dispose() => this.navex.Cancel();

    /// <summary>Call every framework update after the player's current world was refreshed.</summary>
    public void Update()
    {
        if (this.pending is HuntTravelTarget target)
        {
            if (DateTime.UtcNow > this.pendingUntil)
            {
                this.pending = null;
                this.log.Warning("[我不是猎神] 等待跨服到达超时，已取消后续最近以太之晶传送");
            }
            else
            {
                try
                {
                    if (!Plugin.PlayerState.IsLoaded) return;
                    var currentWorld = Plugin.PlayerState.CurrentWorld.Value.Name.ToString();
                    // The world field can change while the cross-world loading screen is still
                    // up. Do not start the aetheryte teleport or Navex pathing until zoning has
                    // actually finished; otherwise Navex would see a half-loaded map and start
                    // (or fail) too early.
                    var betweenAreas = Plugin.Condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51);
                    if (!IsCrossWorldArrivalReady(currentWorld, target.WorldName, betweenAreas)) return;

                    this.pending = null;
                    if (this.aetheryte.TryTeleport(target, out var message))
                    {
                        this.BeginLabyrinthosFollowUp(target);
                        this.log.Debug("[我不是猎神] 跨服画面加载完毕，开始最近以太之晶传送");
                        if (this.navex.IsEnabled)
                            this.ArmNavexAfterTeleport(target, ref message);
                        this.log.Information("[我不是猎神] 已跨服到 {World}，{Message}", target.WorldName, message);
                    }
                    else
                    {
                        this.log.Warning("[我不是猎神] 已跨服到 {World}，但最近以太之晶传送未发起：{Message}", target.WorldName, message);
                    }
                }
                catch (Exception ex)
                {
                    this.log.Debug(ex, "[我不是猎神] 等待跨服到达时出错");
                }
            }
        }
        this.UpdateLabyrinthosFollowUp();
        this.navex.Update();
    }

    /// <summary>
    /// AetheryteLinkInChat's route for some Labyrinthos points goes to Old Sharlayan first, but its
    /// aethernet node to Hall of Artifice is flagged invisible and therefore never executed.
    /// After that solver finishes in Old Sharlayan, complete the trip with Lifestream's aethernet
    /// command. Direct routes which reach Labyrinthos are left untouched.
    /// </summary>
    private void BeginLabyrinthosFollowUp(HuntTravelTarget target)
    {
        this.labyrinthosFollowUp = null;
        if (target.TerritoryTypeId != LabyrinthosTerritory) return;

        this.labyrinthosFollowUp = target;
        this.labyrinthosFollowUpUntil = DateTime.UtcNow.AddSeconds(30);
        this.labyrinthosSeenOldSharlayan = false;
        try
        {
            if (Plugin.PlayerState.IsLoaded && Plugin.ClientState.TerritoryType == OldSharlayanTerritory)
            {
                this.labyrinthosSeenOldSharlayan = true;
                this.labyrinthosCommandAt = DateTime.UtcNow.AddSeconds(6);
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 读取迷津补全传送初始位置失败");
        }
    }

    private void UpdateLabyrinthosFollowUp()
    {
        if (this.labyrinthosFollowUp is not HuntTravelTarget target) return;
        if (DateTime.UtcNow > this.labyrinthosFollowUpUntil)
        {
            this.labyrinthosFollowUp = null;
            this.log.Debug("[我不是猎神] 迷津小水晶补全传送等待超时，已取消");
            return;
        }

        try
        {
            if (!Plugin.PlayerState.IsLoaded) return;
            var territory = Plugin.ClientState.TerritoryType;
            if (territory == target.TerritoryTypeId)
            {
                this.labyrinthosFollowUp = null;
                return;
            }
            if (territory != OldSharlayanTerritory) return;
            if (!this.labyrinthosSeenOldSharlayan)
            {
                this.labyrinthosSeenOldSharlayan = true;
                this.labyrinthosCommandAt = DateTime.UtcNow.AddSeconds(2);
                this.log.Debug("[我不是猎神] 已抵达旧萨雷安，准备补走迷津小水晶");
                return;
            }
            if (DateTime.UtcNow < this.labyrinthosCommandAt) return;
            if (Plugin.Condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51)) return;
            if (this.lifestream.IsBusy()) return;

            var name = this.ResolveLabyrinthosAethernetName();
            if (string.IsNullOrWhiteSpace(name))
            {
                this.labyrinthosFollowUp = null;
                this.log.Warning("[我不是猎神] 找不到迷津的旧萨雷安小水晶名称，无法补全传送");
                return;
            }

            this.labyrinthosFollowUp = null;
            if (this.lifestream.TryExecuteCommand("li " + name, out var message))
                this.log.Information("[我不是猎神] 已到达旧萨雷安，{Message}（迷津方向的以太之晶）", message);
            else
                this.log.Warning("[我不是猎神] 补走迷津小水晶失败：{Message}", message);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 迷津小水晶补全传送出错");
        }
    }

    private string? ResolveLabyrinthosAethernetName()
    {
        if (!string.IsNullOrWhiteSpace(this.labyrinthosAethernetName))
            return this.labyrinthosAethernetName;
        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Aetheryte>();
            foreach (var row in sheet)
            {
                if (row.Territory.RowId != LabyrinthosTerritory) continue;
                if (row.AethernetGroup == 0 || row.IsAetheryte || !row.Invisible) continue;
                var name = row.AethernetName.Value.Name.ToString().Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                this.labyrinthosAethernetName = name;
                return name;
            }
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 读取迷津小水晶名称出错");
        }
        return null;
    }
}
