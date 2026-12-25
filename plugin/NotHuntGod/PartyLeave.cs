using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using AgentLfg = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentLookingForGroup;
using AddonLfgDetail = FFXIVClientStructs.FFXIV.Client.UI.AddonLookingForGroupDetail;
using AddonSelectYesno = FFXIVClientStructs.FFXIV.Client.UI.AddonSelectYesno;

namespace NotHuntGod;

/// <summary>
/// One-click party exit. Always uses the leave path (never DisbandParty).
/// The game blocks leaving while the party leader is recruiting; in that state
/// this follows Lifestream's workaround: close the detail window, reopen our own
/// Party Finder listing, click End Recruitment, wait for the recruitment flag to
/// clear, then leave with /leave. The party itself is not disbanded.
/// </summary>
public sealed unsafe class PartyLeaveService
{
    private enum Stage
    {
        Idle,
        ClosingDetail,
        WaitingDetailGone,
        OpeningOwnListing,
        WaitingOwnDetail,
        WaitingRecruitmentGone,
        WaitingPartyGone,
    }

    private readonly Configuration config;
    private readonly IPartyList partyList;
    private readonly IPlayerState playerState;
    private readonly ICondition condition;
    private readonly IGameGui gameGui;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;
    private Stage stage = Stage.Idle;
    private DateTime deadline = DateTime.MinValue;
    private DateTime nextTryAt = DateTime.MinValue;
    private bool promptClicked;
    private bool startedWithParty;
    private string lastStatus = "尚未使用";

    public PartyLeaveService(Configuration config, IPartyList partyList, IPlayerState playerState, ICondition condition,
        IGameGui gameGui, IChatGui chatGui, IPluginLog log)
    {
        this.config = config;
        this.partyList = partyList;
        this.playerState = playerState;
        this.condition = condition;
        this.gameGui = gameGui;
        this.chatGui = chatGui;
        this.log = log;
    }

    public bool ButtonVisible => this.config.HuntLeavePartyEnabled;

    public string LastStatus => this.lastStatus;

    public bool Begin(out string message)
    {
        if (this.stage != Stage.Idle)
        {
            message = this.lastStatus;
            return false;
        }

        try
        {
            if (!this.playerState.IsLoaded)
            {
                message = "当前角色尚未就绪。";
                this.lastStatus = message;
                return false;
            }

            if (Plugin.Recruit.IsBusy)
                Plugin.Recruit.CancelPending();

            this.startedWithParty = this.partyList.Length >= 2;
            if (this.condition[ConditionFlag.RecruitingWorldOnly])
            {
                // While our own Party Finder listing is up the game refuses to leave.
                // End the listing first (Lifestream does the same before world travel).
                this.stage = Stage.ClosingDetail;
                this.deadline = DateTime.UtcNow.AddSeconds(15);
                this.nextTryAt = DateTime.UtcNow;
                this.promptClicked = false;
                this.lastStatus = "正在结束队员招募…";
                message = this.lastStatus;
                return true;
            }

            if (!this.startedWithParty)
            {
                message = "当前不在队伍中。";
                this.lastStatus = message;
                return false;
            }

            this.stage = Stage.WaitingPartyGone;
            this.deadline = DateTime.UtcNow.AddSeconds(5);
            this.lastStatus = "正在退出队伍…";
            this.SendLeave();
            if (this.stage == Stage.Idle) // /leave could not be dispatched
            {
                message = this.lastStatus;
                return false;
            }
            message = this.lastStatus;
            return true;
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 一键退队启动失败");
            this.stage = Stage.Idle;
            message = "退队失败：" + ex.Message;
            this.lastStatus = message;
            return false;
        }
    }

    public void Update()
    {
        if (this.stage == Stage.Idle) return;
        var now = DateTime.UtcNow;
        if (now >= this.deadline)
        {
            this.Fail(this.stage == Stage.WaitingPartyGone
                ? "退队超时，请确认当前队伍状态。"
                : "结束队员招募超时，尚未退出队伍。");
            return;
        }

        try
        {
            switch (this.stage)
            {
                case Stage.ClosingDetail:
                {
                    var detail = this.GetVisibleDetail();
                    if (detail is null)
                    {
                        this.stage = Stage.OpeningOwnListing;
                        this.nextTryAt = now;
                        return;
                    }
                    if (detail->IsReady)
                    {
                        detail->AtkUnitBase.Close(true);
                        this.stage = Stage.WaitingDetailGone;
                        this.nextTryAt = now.AddMilliseconds(100);
                    }
                    return;
                }
                case Stage.WaitingDetailGone:
                {
                    if (now < this.nextTryAt) return;
                    var detail = this.GetVisibleDetail();
                    if (detail is null)
                    {
                        this.stage = Stage.OpeningOwnListing;
                        this.nextTryAt = now;
                        return;
                    }
                    if (detail->IsReady)
                        detail->AtkUnitBase.Close(true);
                    this.nextTryAt = now.AddMilliseconds(100);
                    return;
                }
                case Stage.OpeningOwnListing:
                {
                    if (now < this.nextTryAt) return;
                    var agent = AgentLfg.Instance();
                    if (agent is null || this.playerState.ContentId == 0)
                    {
                        this.nextTryAt = now.AddMilliseconds(250);
                        return;
                    }
                    if (agent->OpenListingByContentId(this.playerState.ContentId))
                    {
                        this.stage = Stage.WaitingOwnDetail;
                        this.nextTryAt = now.AddMilliseconds(700);
                    }
                    else
                    {
                        this.nextTryAt = now.AddMilliseconds(250);
                    }
                    return;
                }
                case Stage.WaitingOwnDetail:
                {
                    var detail = this.GetVisibleDetail();
                    if (detail is not null && detail->IsReady)
                    {
                        var button = detail->GetComponentButtonById(110);
                        if (button is not null && button->IsEnabled)
                        {
                            ClickButton(&detail->AtkUnitBase, button);
                            this.stage = Stage.WaitingRecruitmentGone;
                            this.nextTryAt = now.AddMilliseconds(200);
                            this.promptClicked = false;
                            return;
                        }
                    }
                    if (now >= this.nextTryAt)
                    {
                        // The detail/buttons may still be populating after opening.
                        this.stage = Stage.OpeningOwnListing;
                        this.nextTryAt = now;
                    }
                    return;
                }
                case Stage.WaitingRecruitmentGone:
                {
                    if (!this.condition[ConditionFlag.RecruitingWorldOnly])
                    {
                        this.lastStatus = "正在退出队伍…";
                        this.SendLeave();
                        if (this.stage == Stage.Idle) return;
                        this.stage = Stage.WaitingPartyGone;
                        this.deadline = now.AddSeconds(5);
                        return;
                    }
                    if (now >= this.nextTryAt)
                    {
                        this.nextTryAt = now.AddMilliseconds(200);
                        this.TryConfirmRecruitmentPrompt();
                    }
                    return;
                }
                case Stage.WaitingPartyGone:
                {
                    if (this.partyList.Length < 2)
                        this.Finish(this.startedWithParty ? "已退出队伍。" : "已结束队员招募。");
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 一键退队执行失败");
            this.Fail("退队失败：" + ex.Message);
        }
    }

    public void CancelPending()
    {
        this.stage = Stage.Idle;
        this.nextTryAt = DateTime.MinValue;
        this.deadline = DateTime.MinValue;
    }

    private void SendLeave()
    {
        try
        {
            var message = Utf8String.FromString("/leave");
            try
            {
                var uiModule = UIModule.Instance();
                if (uiModule == null) throw new InvalidOperationException("UIModule is unavailable");
                uiModule->ProcessChatBoxEntry(message, 0, false);
            }
            finally
            {
                message->Dtor(true);
            }
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "[我不是猎神] 一键退队发送 /leave 失败");
            this.Finish("退队指令发送失败：" + ex.Message);
        }
    }

    private void TryConfirmRecruitmentPrompt()
    {
        if (this.promptClicked) return;
        var pointer = this.gameGui.GetAddonByName("SelectYesno");
        if (pointer.IsNull) return;
        var addon = (AddonSelectYesno*)pointer.Address;
        if (addon == null || !addon->AtkUnitBase.IsVisible || addon->YesButton == null ||
            !addon->YesButton->IsEnabled)
            return;

        string prompt;
        try
        {
            prompt = addon->PromptText != null ? addon->PromptText->NodeText.ToString() : string.Empty;
        }
        catch
        {
            return;
        }
        if (!prompt.Contains("招募", StringComparison.Ordinal) &&
            !prompt.Contains("募集", StringComparison.Ordinal) &&
            !prompt.Contains("recruit", StringComparison.OrdinalIgnoreCase))
            return;

        ClickButton(&addon->AtkUnitBase, addon->YesButton);
        this.promptClicked = true;
    }

    private AddonLfgDetail* GetVisibleDetail()
    {
        var pointer = this.gameGui.GetAddonByName("LookingForGroupDetail");
        if (pointer.IsNull) return null;
        var detail = (AddonLfgDetail*)pointer.Address;
        return detail->AtkUnitBase.IsVisible ? detail : null;
    }

    private void Finish(string message)
    {
        this.lastStatus = message;
        this.stage = Stage.Idle;
        this.nextTryAt = DateTime.MinValue;
        this.deadline = DateTime.MinValue;
        this.log.Information("[我不是猎神] 一键退队：{Message}", message);
        try { this.chatGui.Print("[我不是猎神] " + message); } catch { }
    }

    private void Fail(string message)
    {
        this.lastStatus = message;
        this.stage = Stage.Idle;
        this.nextTryAt = DateTime.MinValue;
        this.deadline = DateTime.MinValue;
        this.log.Warning("[我不是猎神] 一键退队：{Message}", message);
        try { this.chatGui.Print("[我不是猎神] " + message); } catch { }
    }

    private static void ClickButton(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (addon == null || button == null) return;
        var resNode = GetOwnerResNode(&button->AtkComponentBase);
        if (resNode == null) return;
        var listener = (AtkEventListener*)addon;
        var evt = (AtkEvent*)resNode->AtkEventManager.Event;
        if (evt != null)
        {
            var simulated = *evt;
            simulated.State.EventType = AtkEventType.ButtonClick;
            simulated.State.ReturnFlags = 0;
            simulated.State.StateFlags = 0;
            listener->ReceiveEvent(AtkEventType.ButtonClick, (int)evt->Param, &simulated);
            return;
        }

        var synthetic = new AtkEvent
        {
            Node = resNode,
            Target = (AtkEventTarget*)&resNode->AtkEventTarget,
            Listener = listener,
            Param = resNode->NodeId,
        };
        synthetic.State.EventType = AtkEventType.ButtonClick;
        synthetic.State.ReturnFlags = 0;
        synthetic.State.StateFlags = 0;
        listener->ReceiveEvent(AtkEventType.ButtonClick, (int)resNode->NodeId, &synthetic);
    }

    private static AtkResNode* GetOwnerResNode(AtkComponentBase* component)
    {
        return component->OwnerNode != null
            ? &component->OwnerNode->AtkResNode
            : component->AtkResNode;
    }
}
