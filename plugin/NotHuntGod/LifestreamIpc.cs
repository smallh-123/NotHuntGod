using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace NotHuntGod;

/// <summary>
/// Optional integration with Lifestream through its public Dalamud IPC.
/// Same-world clicks use Lifestream's "tp" command; other worlds use its
/// TPAndChangeWorld(world, isDcTransfer: false, secondaryTeleport, ...) IPC.
/// Since FFXIV 7.58 the aetheryte "Visit Another World Server" flow also offers
/// other logical data centers in the same region, so CN cross-server travel must
/// NOT use Lifestream's legacy isDcTransfer:true / Data Center Travel path.
/// The secondary teleport is the target territory name (Lifestream resolves it
/// to that territory's aetheryte). Lifestream is optional and may be unavailable.
/// </summary>
public sealed class LifestreamIpc
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly IPluginLog log;

    private ICallGateSubscriber<string, object>? executeCommand;
    private ICallGateSubscriber<string, bool, string?, bool, int?, bool?, bool?, object>? tpAndChangeWorld;
    private ICallGateSubscriber<bool>? isBusy;

    public LifestreamIpc(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.log = log;
    }

    /// <summary>
    /// Ask Lifestream to go to <paramref name="targetWorld"/> when needed, then to aetheryte in
    /// <paramref name="territory"/>. Returns false with a user-facing Chinese reason if unavailable.
    /// </summary>
    public bool TryTravel(string currentWorld, string targetWorld, string territory, out string message)
    {
        message = string.Empty;
        if (Plugin.IsInDuty())
        {
            message = "当前在副本中，已禁用 Lifestream 传送。";
            return false;
        }
        if (string.IsNullOrWhiteSpace(targetWorld) || string.IsNullOrWhiteSpace(territory))
        {
            message = "目标服务器或地图为空，无法请求 Lifestream。";
            return false;
        }

        try
        {
            if (string.Equals(currentWorld, targetWorld, StringComparison.Ordinal))
            {
                this.executeCommand ??= this.pluginInterface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand");
                if (!this.executeCommand.HasAction)
                {
                    message = "未检测到 Lifestream（需要安装并在 /xlplugins 中启用）。";
                    return false;
                }

                this.executeCommand.InvokeAction("tp " + territory);
                message = $"已请 Lifestream 传送到 {territory}";
                return true;
            }

            this.tpAndChangeWorld ??= this.pluginInterface.GetIpcSubscriber<string, bool, string?, bool, int?, bool?, bool?, object>(
                "Lifestream.TPAndChangeWorld");
            if (!this.tpAndChangeWorld.HasAction)
            {
                message = "未检测到 Lifestream（需要安装并在 /xlplugins 中启用）。";
                return false;
            }

            // Use the 7.58+ aetheryte world-visit flow for all CN worlds: isDcTransfer must be false.
            // secondaryTeleport=<territory>, noSecondaryTeleport=false, gateway=default, doNotify=true, returnToGateway=default.
            this.tpAndChangeWorld.InvokeAction(targetWorld, false, territory, false, null, true, null);
            message = $"已请 Lifestream 经以太之晶跨服到 {targetWorld}，并传送到 {territory}";
            return true;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 调用 Lifestream IPC 失败");
            message = "Lifestream 未启用或 IPC 调用失败，请确认 Lifestream 已安装并启用。";
            return false;
        }
    }

    /// <summary>
    /// World-visit only. The caller teleports to the nearest aetheryte after arrival via
    /// Divination.AetheryteLinkInChat. We deliberately disable Lifestream's own secondary teleport
    /// (noSecondaryTeleport=true) so its configured default cannot override the nearest-aetheryte choice.
    /// </summary>
    public bool TryChangeWorld(string currentWorld, string targetWorld, out string message)
    {
        message = string.Empty;
        if (Plugin.IsInDuty())
        {
            message = "当前在副本中，已禁用 Lifestream 传送。";
            return false;
        }
        if (string.IsNullOrWhiteSpace(targetWorld))
        {
            message = "目标服务器为空，无法请求 Lifestream。";
            return false;
        }
        if (string.Equals(currentWorld, targetWorld, StringComparison.Ordinal))
        {
            message = "已经在目标服务器。";
            return true;
        }

        try
        {
            if (this.IsBusy())
            {
                message = "Lifestream 正忙，请等当前传送结束后再试。";
                return false;
            }

            this.tpAndChangeWorld ??= this.pluginInterface.GetIpcSubscriber<string, bool, string?, bool, int?, bool?, bool?, object>(
                "Lifestream.TPAndChangeWorld");
            if (!this.tpAndChangeWorld.HasAction)
            {
                message = "未检测到 Lifestream（需要安装并在 /xlplugins 中启用）。";
                return false;
            }

            // 7.58+ aetheryte world-visit flow (isDcTransfer=false), no secondary teleport.
            this.tpAndChangeWorld.InvokeAction(targetWorld, false, null, true, null, true, null);
            message = $"已请 Lifestream 经以太之晶跨服到 {targetWorld}";
            return true;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 调用 Lifestream IPC 失败");
            message = "Lifestream 未启用或 IPC 调用失败，请确认 Lifestream 已安装并启用。";
            return false;
        }
    }

    public bool IsBusy()
    {
        try
        {
            this.isBusy ??= this.pluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy");
            return this.isBusy.HasFunction && this.isBusy.InvokeFunc();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Send a command to Lifestream, e.g. an aethernet transfer that AetheryteLinkInChat's
    /// route solver cannot express because the Labyrinthos destination shard is marked invisible.
    /// </summary>
    public bool TryExecuteCommand(string command, out string message)
    {
        message = string.Empty;
        try
        {
            this.executeCommand ??= this.pluginInterface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand");
            if (!this.executeCommand.HasAction)
            {
                message = "未检测到 Lifestream（需要安装并在 /xlplugins 中启用）。";
                return false;
            }

            this.executeCommand.InvokeAction(command);
            message = "已请 Lifestream 执行 " + command;
            return true;
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, "[我不是猎神] 调用 Lifestream ExecuteCommand 失败");
            message = "Lifestream 未启用或 IPC 调用失败。";
            return false;
        }
    }
}
