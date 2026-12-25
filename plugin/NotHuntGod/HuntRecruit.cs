using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using AgentLfg = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentLookingForGroup;
using AddonLfg = FFXIVClientStructs.FFXIV.Client.UI.AddonLookingForGroupCondition;

namespace NotHuntGod;

/// <summary>
/// One-click Party Finder recruitment for the fixed "The Hunt" category.
/// Fills the native recruitment form, submits it, and confirms the game's own
/// party-composition prompt when necessary. No network API is involved.
/// </summary>
public sealed unsafe class HuntRecruitService
{
    private const int MaxCommentBytes = 191;
    private const int SpecificDutyFlagOffset = 0x12;
    private const uint BlueMageGameBit = 24;
    // Bits 1..32 for ClassJob rows 1-7 and 19-43 (the game's slot mask layout).
    private const ulong AllJobsMask = 0x1FFFFFFFEUL;
    private static readonly uint[] CombatJobIds =
    [
        1, 2, 3, 4, 5, 6, 7,
        19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43,
    ];

    private enum Stage
    {
        Idle,
        ClosingCondition,
        WaitingGroupWindow,
        WaitingConditionWindow,
        WaitingCategorySettle,
        WaitingSlotsSettle,
        WaitingGeneralSettle,
        WaitingSubmit,
    }

    private readonly Configuration config;
    private readonly IPluginLog log;
    private readonly IGameGui gameGui;
    private Stage stage;
    private DateTime nextStepAt;
    private DateTime deadline;

    public HuntRecruitService(Configuration config, IPluginLog log, IGameGui gameGui)
    {
        this.config = config;
        this.log = log;
        this.gameGui = gameGui;
        this.config.HuntRecruitComment ??= string.Empty;
    }

    public Configuration Config => this.config;

    public bool IsBusy => this.stage != Stage.Idle;

    public string LastStatus { get; private set; } = string.Empty;

    /// <summary>Stop an in-progress one-click recruit before the player leaves the party.</summary>
    public void CancelPending()
    {
        if (this.stage == Stage.Idle) return;
        this.stage = Stage.Idle;
        this.LastStatus = "已取消一键招募。";
    }

    public static string NormalizeComment(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MaxCommentBytes) break;
            builder.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        return builder.ToString();
    }

    public bool Begin(out string message)
    {
        message = string.Empty;
        if (this.stage != Stage.Idle)
        {
            message = "一键招募正在进行中…";
            return false;
        }
        if (!Plugin.PlayerState.IsLoaded)
        {
            message = "角色尚未加载，无法一键招募。";
            return false;
        }
        if (Plugin.IsInDuty())
        {
            message = "当前在副本中，无法一键招募。";
            return false;
        }
        if (Plugin.Condition[ConditionFlag.InCombat])
        {
            message = "战斗中无法发布招募，请先脱离战斗。";
            return false;
        }
        if (Plugin.Condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51))
        {
            message = "正在切换区域，稍后再试。";
            return false;
        }

        try
        {
            var agent = AgentLfg.Instance();
            if (agent == null)
            {
                message = "无法访问游戏招募界面。";
                return false;
            }

            if (this.GetConditionAddon() != null)
            {
                var condition = this.GetConditionAddon();
                if (condition->CancelButton == null)
                {
                    message = "招募条件窗口无法关闭，请手动关闭后重试。";
                    return false;
                }
                ClickButton(&condition->AtkUnitBase, condition->CancelButton);
                this.stage = Stage.ClosingCondition;
                this.nextStepAt = DateTime.UtcNow.AddMilliseconds(250);
                this.deadline = DateTime.UtcNow.AddSeconds(10);
                message = "正在重新打开招募条件…";
                return true;
            }

            this.OpenRecruitmentWindow(agent);
            message = "正在一键招募：打开招募条件…";
            return true;
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "[我不是猎神] 一键招募启动失败");
            message = "一键招募启动失败，详见面游戏日志。";
            return false;
        }
    }

    public void Update()
    {
        if (this.stage == Stage.Idle) return;
        try
        {
            var now = DateTime.UtcNow;
            if (now > this.deadline)
            {
                this.Fail("等待招募窗口超时，请确认当前可以招募（不是队员、不在副本或排队中）。");
                return;
            }

            switch (this.stage)
            {
                case Stage.ClosingCondition:
                    if (this.GetConditionAddon() == null && now >= this.nextStepAt)
                    {
                        var agent = AgentLfg.Instance();
                        if (agent == null)
                        {
                            this.Fail("无法访问游戏招募界面。");
                            return;
                        }
                        this.OpenRecruitmentWindow(agent);
                    }
                    break;

                case Stage.WaitingGroupWindow:
                {
                    var addonBase = this.GetVisibleAddon("LookingForGroup");
                    if (addonBase == null) return;
                    var addon = (FFXIVClientStructs.FFXIV.Client.UI.AddonLookingForGroup*)addonBase;
                    var button = addon->RecruitMembersButton;
                    if (button == null || !button->IsEnabled) return;
                    var agent = AgentLfg.Instance();
                    if (agent == null)
                    {
                        this.Fail("无法访问游戏招募界面。");
                        return;
                    }
                    this.WriteAll(agent);
                    this.log.Information("[我不是猎神] 一键招募：点击「开始招募队员」");
                    ClickButton(addonBase, button);
                    this.stage = Stage.WaitingConditionWindow;
                    this.nextStepAt = now.AddMilliseconds(300);
                    this.deadline = now.AddSeconds(8);
                    break;
                }

                case Stage.WaitingConditionWindow:
                {
                    var addon = this.GetConditionAddon();
                    if (addon == null || now < this.nextStepAt) return;
                    this.log.Information("[我不是猎神] 一键招募：招募条件窗口已打开");
                    var agent = AgentLfg.Instance();
                    if (agent == null)
                    {
                        this.Fail("无法访问游戏招募界面。");
                        return;
                    }
                    this.WriteCategory(agent);
                    this.stage = Stage.WaitingCategorySettle;
                    this.nextStepAt = now.AddMilliseconds(500);
                    break;
                }

                case Stage.WaitingCategorySettle:
                {
                    if (this.GetConditionAddon() == null || now < this.nextStepAt) return;
                    var agent = AgentLfg.Instance();
                    if (agent == null)
                    {
                        this.Fail("无法访问游戏招募界面。");
                        return;
                    }
                    this.WriteSlots(agent);
                    this.stage = Stage.WaitingSlotsSettle;
                    this.nextStepAt = now.AddMilliseconds(500);
                    break;
                }

                case Stage.WaitingSlotsSettle:
                {
                    var addon = this.GetConditionAddon();
                    if (addon == null || now < this.nextStepAt) return;
                    var agent = AgentLfg.Instance();
                    if (agent == null)
                    {
                        this.Fail("无法访问游戏招募界面。");
                        return;
                    }
                    this.WriteGeneral(agent);
                    this.SyncGeneralControls(addon);
                    this.stage = Stage.WaitingGeneralSettle;
                    this.nextStepAt = now.AddMilliseconds(500);
                    break;
                }

                case Stage.WaitingGeneralSettle:
                {
                    var addon = this.GetConditionAddon();
                    if (addon == null || now < this.nextStepAt) return;
                    var button = addon->RecruitMembersButton;
                    if (button == null || !button->IsEnabled) return;
                    this.log.Information("[我不是猎神] 一键招募：提交怪物狩猎招募");
                    ClickButton(&addon->AtkUnitBase, button);
                    this.stage = Stage.WaitingSubmit;
                    this.nextStepAt = now.AddMilliseconds(150);
                    this.deadline = now.AddSeconds(10);
                    break;
                }

                case Stage.WaitingSubmit:
                {
                    if (now < this.nextStepAt) return;
                    if (this.TryConfirmYesNo()) return;
                    if (now >= this.nextStepAt.AddMilliseconds(750))
                    {
                        this.LastStatus = "一键招募已提交。";
                        this.log.Information("[我不是猎神] 一键招募已提交：怪物狩猎");
                        Plugin.ChatGui.Print("[我不是猎神] 一键招募已提交（怪物狩猎）。");
                        this.stage = Stage.Idle;
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            this.log.Error(ex, "[我不是猎神] 一键招募执行异常");
            this.Fail("一键招募执行异常，详见面游戏日志。");
        }
    }

    private void OpenRecruitmentWindow(AgentLfg* agent)
    {
        agent->SearchAreaTab = 0;
        this.WriteAll(agent);
        if (this.GetVisibleAddon("LookingForGroup") == null)
            agent->Show();
        this.stage = Stage.WaitingGroupWindow;
        this.deadline = DateTime.UtcNow.AddSeconds(12);
        this.nextStepAt = DateTime.UtcNow;
    }

    private void Fail(string message)
    {
        this.stage = Stage.Idle;
        this.LastStatus = message;
        this.log.Warning("[我不是猎神] 一键招募中止：{Message}", message);
        Plugin.ChatGui.Print("[我不是猎神] 一键招募中止：" + message);
    }

    private void WriteAll(AgentLfg* agent)
    {
        this.WriteCategory(agent);
        this.WriteSlots(agent);
        this.WriteGeneral(agent);
    }

    private void WriteCategory(AgentLfg* agent)
    {
        var recruitment = &agent->StoredRecruitmentInfo;
        recruitment->SelectedCategory = AgentLfg.DutyCategory.TheHunt;
        recruitment->SelectedDutyId = 0;
        *((byte*)recruitment + SpecificDutyFlagOffset) = 0;
    }

    private void WriteSlots(AgentLfg* agent)
    {
        var recruitment = &agent->StoredRecruitmentInfo;
        var flags = recruitment->SlotFlags;
        // Only the eight slots of the main party are used for a normal Hunt listing;
        // SlotFlags itself is a 48-element span for other group layouts.
        for (var i = 0; i < 8; i++) flags[i] = AllJobsMask;

        var jobIndex = Array.IndexOf(CombatJobIds, Plugin.PlayerState.ClassJob.RowId);
        if (jobIndex >= 0) flags[0] = 1UL << (jobIndex + 1);
        if (this.config.HuntRecruitBlueMageSlotAndIl531)
            flags[7] = 1UL << (int)BlueMageGameBit;
    }

    private void WriteGeneral(AgentLfg* agent)
    {
        var recruitment = &agent->StoredRecruitmentInfo;
        var blueMageAndIl = this.config.HuntRecruitBlueMageSlotAndIl531;
        recruitment->Objective = AgentLfg.Objective.None;
        recruitment->BeginnerFriendly = 0;
        recruitment->CompletionStatus = AgentLfg.CompletionStatus.None;
        recruitment->DutyFinderSettingFlags = AgentLfg.DutyFinderSetting.None;
        agent->AvgItemLv = (ushort)(blueMageAndIl ? 531 : 1);
        agent->AvgItemLvEnabled = (byte)(blueMageAndIl ? 1 : 0);
        recruitment->LootRule = AgentLfg.LootRule.Normal;
        recruitment->Password = 10000;
        recruitment->LanguageFlags = AgentLfg.Language.Japanese | AgentLfg.Language.English |
                                     AgentLfg.Language.German | AgentLfg.Language.French;
        recruitment->NumberOfSlotsInMainParty = 8;
        recruitment->NumberOfGroups = 1;
        recruitment->LimitRecruitingToWorld = (byte)(this.config.HuntRecruitLimitToWorld ? 0 : 1);
        recruitment->OnePlayerPerJob = 0;

        var comment = NormalizeComment(this.config.HuntRecruitComment);
        this.config.HuntRecruitComment = comment;
        var span = recruitment->Comment;
        span.Clear();
        Encoding.UTF8.GetBytes(comment).AsSpan().CopyTo(span);
    }

    private void SyncGeneralControls(AddonLfg* addon)
    {
        if (addon->CommentTextInput != null)
            addon->CommentTextInput->SetText(Encoding.UTF8.GetBytes(NormalizeComment(this.config.HuntRecruitComment)));
        SetChecked(addon->LimitToWorldServerCheckbox, this.config.HuntRecruitLimitToWorld);
        SetChecked(addon->OnePlayerPerJobCheckbox, false);
        SetChecked(addon->BeginnersWelcomeCheckBox, false);
        SetChecked(addon->FormPrivatePartyCheckbox, false);
        SetChecked(addon->CompletionStatusCheckBox, false);
        SetChecked(addon->UnrestrictedPartyCheckBox, false);
        SetChecked(addon->MinimumItemLevelCheckBox, false);
        SetChecked(addon->SilenceEchoCheckbox, false);
        SetChecked(addon->RemoveRoleRestrictionsCheckBox, false);

        var blueMageAndIl = this.config.HuntRecruitBlueMageSlotAndIl531;
        SetChecked(addon->AvgItemLevelCheckbox, blueMageAndIl);
        if (blueMageAndIl && addon->AvgItemLevelNumericInput != null)
        {
            addon->AvgItemLevelNumericInput->SetValue(531);
            addon->AvgItemLevelNumericInput->Value = 531;
            addon->AvgItemLevelNumericInput->UpdateTextNode();
        }

        var languages = (AtkComponentCheckBox**)((byte*)addon + 0x378);
        for (var i = 0; i < 4; i++) SetChecked(languages[i], true);
    }

    private bool TryConfirmYesNo()
    {
        var pointer = this.gameGui.GetAddonByName("SelectYesno");
        if (pointer.IsNull) return false;
        var addon = (AddonSelectYesno*)pointer.Address;
        if (addon == null || !addon->AtkUnitBase.IsVisible || addon->YesButton == null) return false;
        ClickButton(&addon->AtkUnitBase, addon->YesButton);
        this.LastStatus = "一键招募已提交。";
        this.log.Information("[我不是猎神] 一键招募已提交：怪物狩猎（已确认游戏提示）");
        Plugin.ChatGui.Print("[我不是猎神] 一键招募已提交（怪物狩猎）。");
        this.stage = Stage.Idle;
        return true;
    }

    private AddonLfg* GetConditionAddon()
    {
        var pointer = this.gameGui.GetAddonByName("LookingForGroupCondition");
        if (pointer.IsNull) return null;
        var addon = (AddonLfg*)pointer.Address;
        return addon->AtkUnitBase.IsVisible ? addon : null;
    }

    private AtkUnitBase* GetVisibleAddon(string name)
    {
        var pointer = this.gameGui.GetAddonByName(name);
        if (pointer.IsNull) return null;
        var addon = (AtkUnitBase*)pointer.Address;
        return addon->IsVisible ? addon : null;
    }

    private static void SetChecked(AtkComponentCheckBox* checkbox, bool value)
    {
        if (checkbox != null) checkbox->SetChecked(value);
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
