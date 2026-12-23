using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace NotHuntGod;

/// <summary>The destination of a left-click travel: latest reported position and its map identity.</summary>
public readonly record struct HuntTravelTarget(
    uint TerritoryTypeId,
    uint MapId,
    float X,
    float Y,
    uint WorldId,
    string WorldName,
    string TerritoryName);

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
    private readonly IPluginLog log;
    private HuntTravelTarget? pending;
    private DateTime pendingUntil;

    public HuntTravelService(LifestreamIpc lifestream, AetheryteLinkIpc aetheryte, IPluginLog log)
    {
        this.lifestream = lifestream;
        this.aetheryte = aetheryte;
        this.log = log;
    }

    public bool HasPending => this.pending.HasValue;

    public bool TravelTo(string currentWorld, HuntTravelTarget target, out string message)
    {
        this.pending = null;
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
                return true;
            // Graceful fallback when AetheryteLinkInChat is not installed: old Lifestream territory teleport.
            return this.lifestream.TryTravel(currentWorld, target.WorldName, target.TerritoryName, out message);
        }

        if (this.aetheryte.IsAvailable)
        {
            if (!this.lifestream.TryChangeWorld(currentWorld, target.WorldName, out message))
                return false;
            this.pending = target;
            this.pendingUntil = DateTime.UtcNow.AddMinutes(5);
            message += $"；抵达后将自动用 AetheryteLinkInChat 传送到 {target.TerritoryName} 离坐标最近的以太之晶";
            return true;
        }

        if (!this.lifestream.TryTravel(currentWorld, target.WorldName, target.TerritoryName, out message))
            return false;
        message += "（未检测到 AetheryteLinkInChat，改用 Lifestream 区域以太之晶传送）";
        return true;
    }

    /// <summary>Call every framework update after the player's current world was refreshed.</summary>
    public void Update()
    {
        if (this.pending is not HuntTravelTarget target)
            return;
        if (DateTime.UtcNow > this.pendingUntil)
        {
            this.pending = null;
            this.log.Warning("[我不是猎神] 等待跨服到达超时，已取消后续最近以太之晶传送");
            return;
        }

        try
        {
            if (!Plugin.PlayerState.IsLoaded) return;
            var currentWorld = Plugin.PlayerState.CurrentWorld.Value.Name.ToString();
            if (!string.Equals(currentWorld, target.WorldName, StringComparison.Ordinal)) return;

            this.pending = null;
            if (this.aetheryte.TryTeleport(target, out var message))
                this.log.Information("[我不是猎神] 已跨服到 {World}，{Message}", target.WorldName, message);
            else
                this.log.Warning("[我不是猎神] 已跨服到 {World}，但最近以太之晶传送未发起：{Message}", target.WorldName, message);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 等待跨服到达时出错");
        }
    }
}
