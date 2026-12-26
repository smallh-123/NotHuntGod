using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;

namespace NotHuntGod.UI;

/// <summary>Small in-game settings / about window for the live-data prototype.</summary>
public sealed class SettingsWindow : Window
{
    private readonly HuntController controller;
    private readonly LiveHuntClient live;
    private readonly string iconPath;
    private ISharedImmediateTexture? iconTexture;
    private string? recruitCommentBuffer;
    private List<PluginRequirementStatus> prerequisiteStatuses = [];
    private DateTime nextPrerequisiteCheckAt = DateTime.MinValue;
    private string waitPointMessage = string.Empty;

    public SettingsWindow(HuntController controller, HuntIcons icons, string pluginDirectory, LiveHuntClient live)
        : base("设置 · 我不是猎神###NotHuntGodSettings")
    {
        this.controller = controller;
        this.live = live;
        this.iconPath = Path.Combine(pluginDirectory, "images", "icon.png");
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(620, 480),
            MaximumSize = new Vector2(980, 820),
        };
        this.Size = new Vector2(760, 620);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.Flags = ImGuiWindowFlags.NoCollapse;
    }

    public override void Draw()
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
        try
        {
            this.DrawCore();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[我不是猎神] 设置窗口绘制异常");
            ImGui.TextColored(Theme.Danger, "设置窗口绘制异常，已记录到日志。");
            ImGui.TextWrapped(ex.Message);
        }
        finally
        {
            ImGui.PopStyleColor();
        }
    }

    private void DrawCore()
    {
        ImGui.TextColored(Theme.Gold, "我不是猎神 · 实时快照版 v0.4.06");
        ImGui.TextDisabled("一款便捷的狩猎插件，让你舒适的享用s怪，降低狩猎阙值");
        ImGui.Separator();

        if (!ImGui.BeginTabBar("##nhg_settings_tabs"))
            return;

        this.DrawConditionsTab();
        this.DrawAppearanceTab();
        this.DrawRecruitTab();
        this.DrawNotificationTab();
        this.DrawRelayTab();
        this.DrawAboutTab();

        ImGui.EndTabBar();
    }

    private void DrawConditionsTab()
    {
        if (!ImGui.BeginTabItem("出发条件"))
            return;

        ImGui.Spacing();
        ImGui.TextUnformatted("这些条件会立刻重算当前路线判断，不影响“暂无情报”。");
        ImGui.Spacing();

        var crossDc = this.controller.CrossDcAllowed;
        if (ImGui.Checkbox("允许跨大区远行", ref crossDc))
            this.controller.ToggleCrossDc(crossDc);
        ImGui.TextWrapped("默认关闭。开启后，跨大区的存活 S 级会按跨服路线重新判定。平台不提供跨服排队或耗时，因此不估算这些数字。");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Theme.GoldSoft, "Navex 自动寻路（到达后）");
        var config = Plugin.Alerts.Config;
        var pathToNearby = config.HuntNavexPathToNearbyEnabled;
        if (ImGui.Checkbox("寻路到附近（Navex 联动）##nhg_navex_path_to_nearby", ref pathToNearby))
        {
            config.HuntNavexPathToNearbyEnabled = pathToNearby;
            config.Save();
        }
        ImGui.TextWrapped("跨服 / 传送完成后：S / SS 目标有对应刷新点的固定点位就走 B，没有则走距 S 怪 40 米以上的附近安全点位 A；A 优先选无人点，候选点有人也先过去，到达后再做一次 XYZ 小幅微调，要求不与其他玩家重叠，且与 S 怪的距离不减小。SS小怪 / A / B 级仍使用 A。需安装并启用 Navex。");
        if (!Plugin.Travel.NavexAvailable)
            ImGui.TextColored(Theme.Amber, "当前未检测到 Navex；开启后也不会发起寻路。");

        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, "S / SS 固定等待点位（B）");
        var anyNearestPoint = false;
        foreach (var rank in HuntWaitPointService.FixedPointRanks)
        {
            var nearest = Plugin.WaitPoints.FindNearestToPlayer(rank, out _, out _);
            if (nearest is null) continue;
            anyNearestPoint = true;
            var saved = config.HuntNavexFixedPoints?.FirstOrDefault(p =>
                p.TerritoryId == nearest.TerritoryId &&
                string.Equals(p.SpawnRank ?? "S", nearest.Rank, StringComparison.OrdinalIgnoreCase) &&
                p.SpawnIndex == nearest.Index);
            ImGui.PushID("nhg_wait_point_row_" + rank);
            ImGui.TextUnformatted($"{HuntWaitPointService.RankLabel(rank)} 最近刷新点：{nearest.TerritoryName} #{nearest.Index + 1}" +
                                  FormattableString.Invariant($"（地图 {nearest.MapPosition.X:0.0}, {nearest.MapPosition.Y:0.0}）"));
            if (ImGui.Button("一键录入当前位置##nhg_wait_point_save"))
                Plugin.WaitPoints.TryRecordCurrent(rank, out this.waitPointMessage);
            ImGui.SameLine();
            if (ImGui.Button("清除该点固定点位##nhg_wait_point_clear"))
                Plugin.WaitPoints.TryClearCurrentNearest(rank, out this.waitPointMessage);
            ImGui.TextDisabled(saved is null
                ? "该刷新点尚未设置固定点位：使用 A。"
                : FormattableString.Invariant($"已设置固定点位 B（地图 {saved.MapX:0.0}, {saved.MapY:0.0}）：有 B 时使用 B。"));
            ImGui.PopID();
        }
        if (!anyNearestPoint)
            ImGui.TextDisabled("当前位置不在 S / SS 刷新点库覆盖的野外地图，无法录入固定点位。");
        if (!string.IsNullOrEmpty(this.waitPointMessage))
            ImGui.TextWrapped(this.waitPointMessage);

        var ignoreFixedPoints = config.HuntNavexIgnoreFixedPoints;
        if (ImGui.Checkbox("无视所有固定点位，只执行 A 附近安全点位##nhg_navex_ignore_fixed", ref ignoreFixedPoints))
        {
            config.HuntNavexIgnoreFixedPoints = ignoreFixedPoints;
            config.Save();
        }
        ImGui.TextDisabled($"S / SS 刷新点库：{Plugin.SpawnPointLibrary.TerritoryCount} 张野外地图 · {Plugin.SpawnPointLibrary.PointCount} 个刷新点 · 已录入固定点位 {Plugin.WaitPoints.SavedCount} 个。");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Theme.GoldSoft, "信息过旧判定（已延长）");
        ImGui.BulletText($"同服：{HuntController.FreshThresholdText(ReachKind.Same)}内确认；跨服：{HuntController.FreshThresholdText(ReachKind.Dc)}内；跨服：{HuntController.FreshThresholdText(ReachKind.Xdc)}内。");
        ImGui.BulletText("平台不提供排队时间，所以判定只看“世界 / 大区 + 新鲜度 + 出发条件”。");
        ImGui.BulletText("路线是否可用只按最后已知信息判断，不是游戏官方承诺；不显示假的剩余击杀时间。");
        ImGui.BulletText("HP / 已开怪只作暖黄警示，不自动降级；可在后续版本做成开关。");
        ImGui.EndTabItem();
    }

    private void DrawAppearanceTab()
    {
        if (!ImGui.BeginTabItem("外观与操作"))
            return;

        ImGui.Spacing();
        ImGui.TextUnformatted("图标大小");
        foreach (var (value, label) in new[] { ("s", "S · 64 px"), ("m", "M · 88 px（默认）"), ("l", "L · 122 px") })
        {
            if (ImGui.RadioButton(label + "##nhg_density_" + value, this.controller.Density == value))
                this.controller.SetDensity(value);
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("默认排序");
        ImGui.TextDisabled("排序只在打开、改筛选或改排序时变化，不随秒针跳动。");
        if (ImGui.RadioButton("最新确认##nhg_sort_fresh", this.controller.Sort == "fresh")) this.controller.SetSort("fresh");
        if (ImGui.RadioButton("最新发现##nhg_sort_found", this.controller.Sort == "found")) this.controller.SetSort("found");
        if (ImGui.RadioButton("等阶与版本##nhg_sort_rankver", this.controller.Sort == "rankver")) this.controller.SetSort("rankver");
        if (ImGui.RadioButton("地区与地图##nhg_sort_zone", this.controller.Sort == "zone")) this.controller.SetSort("zone");
        ImGui.EndTabItem();
    }

    private void DrawRelayTab()
    {
        if (!ImGui.BeginTabItem("刷新与状态"))
            return;

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.GoldSoft);
        ImGui.TextWrapped("数据来源：OmniToolbox 狩猎播报（本地 IPC）。");
        ImGui.PopStyleColor();
        ImGui.Spacing();
        var status = this.live.GetStatus();
        ImGui.BulletText($"状态：{status.Message}");
        ImGui.BulletText($"更新方式：Omni 狩猎播报事件推送；每 {this.live.Interval.TotalSeconds:0} 秒补读一次本地 IPC 快照。");
        ImGui.BulletText("首次目击起超过 30 分钟仍未收到击杀信息的存活目击，会自动从实时列表清除。");
        ImGui.BulletText("上次成功：" + (status.LastSuccess is DateTimeOffset last ? last.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "尚未成功"));
        ImGui.BulletText($"当前判定位置：{this.controller.CurrentWorld} · {this.controller.CurrentDc}");
        ImGui.BulletText($"全量 S怪图鉴：{this.controller.Hunts.Count} 只（常规 S 级 47 只）");
        ImGui.BulletText($"当前存活：{this.controller.Hunts.Count(h => h.Active)} 只；其余显示“暂无情报”");
        ImGui.Spacing();
        if (ImGui.Button("请求 Omni 刷新狩猎快照"))
            this.live.RequestRefresh();

        ImGui.EndTabItem();
    }

    private void DrawRecruitTab()
    {
        if (!ImGui.BeginTabItem("一键招募"))
            return;

        var config = Plugin.Recruit.Config;
        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, "一键招募设置");
        ImGui.TextWrapped("主界面和精简窗的「一键招募」会按下面的内容，在「怪物狩猎」分组自动发布招募。");
        ImGui.Spacing();
        ImGui.TextUnformatted("招募内容");
        this.recruitCommentBuffer ??= config.HuntRecruitComment;
        if (ImGui.InputTextMultiline("##nhg_recruit_comment", ref this.recruitCommentBuffer, 191, new Vector2(0, 78)))
        {
            var normalized = HuntRecruitService.NormalizeComment(this.recruitCommentBuffer);
            this.recruitCommentBuffer = normalized;
            config.HuntRecruitComment = normalized;
            config.Save();
        }
        ImGui.TextDisabled($"招募留言 · {Encoding.UTF8.GetByteCount(this.recruitCommentBuffer ?? string.Empty)} / 191 字节");
        ImGui.TextDisabled("分类固定为：怪物狩猎。");

        ImGui.Spacing();
        var limitToWorld = config.HuntRecruitLimitToWorld;
        if (ImGui.Checkbox("本服招募（仅招募当前服务器的玩家）##nhg_recruit_world", ref limitToWorld))
        {
            config.HuntRecruitLimitToWorld = limitToWorld;
            config.Save();
        }

        ImGui.Spacing();
        var blueMageAndItemLevel = config.HuntRecruitBlueMageSlotAndIl531;
        if (ImGui.Checkbox("一位成员限定青魔法师，且平均装备品级要求 531 以上##nhg_recruit_blue", ref blueMageAndItemLevel))
        {
            config.HuntRecruitBlueMageSlotAndIl531 = blueMageAndItemLevel;
            config.Save();
        }
        ImGui.TextWrapped("勾选后：最后一个空位只接受青魔法师，并开启平均装备品级 531 的要求。");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextWrapped("点击主界面 / 精简窗的「一键招募」后会直接填写并提交招募，不需要再手动点游戏里的招募按钮。");
        if (!string.IsNullOrWhiteSpace(Plugin.Recruit.LastStatus))
            ImGui.TextDisabled("最近状态：" + Plugin.Recruit.LastStatus);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, "一键退队");
        var showLeaveButton = config.HuntLeavePartyEnabled;
        if (ImGui.Checkbox("显示「一键退队」按钮##nhg_leave_button_visible", ref showLeaveButton))
        {
            config.HuntLeavePartyEnabled = showLeaveButton;
            config.Save();
        }
        ImGui.TextWrapped("开启后，主界面和精简窗的「一键招募」旁边会显示「一键退队」按钮；关闭后按钮不再显示。");
        ImGui.TextWrapped("退队不会解散队伍。如果你正在以队长身份招募队员，会先结束自己的招募，再退出队伍。");
        if (!string.IsNullOrWhiteSpace(Plugin.PartyLeave.LastStatus))
            ImGui.TextDisabled("最近状态：" + Plugin.PartyLeave.LastStatus);
        ImGui.EndTabItem();
    }

    private void DrawNotificationTab()
    {
        if (!ImGui.BeginTabItem("Windows 通知"))
            return;

        var config = Plugin.Alerts.Config;
        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, "Windows 通知设置");
        ImGui.TextWrapped("出现提示的等阶 / 版本范围，请到主界面顶栏的「出现提示」中设置。");
        ImGui.Spacing();

        var alertsEnabled = config.HuntAlertsEnabled;
        if (ImGui.Checkbox("启用出现提示##nhg_notify_enabled", ref alertsEnabled))
        {
            config.HuntAlertsEnabled = alertsEnabled;
            config.Save();
        }

        var toastEnabled = config.HuntAlertToastEnabled;
        if (ImGui.Checkbox("Windows 通知栏提示##nhg_notify_toast", ref toastEnabled))
        {
            config.HuntAlertToastEnabled = toastEnabled;
            config.Save();
        }
        var windowsSoundEnabled = config.HuntAlertWindowsSoundEnabled;
        if (ImGui.Checkbox("Windows 通知开启声音##nhg_notify_windows_sound", ref windowsSoundEnabled))
        {
            config.HuntAlertWindowsSoundEnabled = windowsSoundEnabled;
            config.Save();
        }
        ImGui.TextWrapped("开启声音后，Windows 通知栏弹出提示时会同时播放 Windows 系统提示音（不是游戏内 se 音效）。");
        ImGui.TextWrapped("通知包含：等阶、怪物名字、版本、服务器、区域。只在狩猎怪第一次出现在新快照时提示一次。");
        ImGui.EndTabItem();
    }

    private void DrawAboutTab()
    {
        if (!ImGui.BeginTabItem("关于"))
            return;

        ImGui.Spacing();
        if (this.iconTexture is null && File.Exists(this.iconPath))
            this.iconTexture = Plugin.TextureProvider.GetFromFile(this.iconPath);
        var iconWrap = this.iconTexture?.GetWrapOrDefault();
        if (iconWrap is not null)
            ImGui.Image(iconWrap.Handle, new Vector2(104f, 104f));
        else
            ImGui.Dummy(new Vector2(104f, 104f));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.Spacing();
        ImGui.TextColored(Theme.Gold, "我不是猎神");
        ImGui.TextWrapped("一款便捷的狩猎插件，让你舒适的享用s怪，降低狩猎阙值");
        ImGui.EndGroup();
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        this.DrawPrerequisiteCheck();
        ImGui.EndTabItem();
    }

    private void DrawPrerequisiteCheck()
    {
        if (DateTime.UtcNow >= this.nextPrerequisiteCheckAt)
        {
            try
            {
                this.prerequisiteStatuses = PluginDependencies.Evaluate(Plugin.PluginInterface.InstalledPlugins);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "[我不是猎神] 读取前置插件状态失败");
                this.prerequisiteStatuses = [];
            }
            this.nextPrerequisiteCheckAt = DateTime.UtcNow.AddSeconds(1);
        }

        ImGui.TextColored(Theme.GoldSoft, "前置插件检测");
        ImGui.TextWrapped("功能相关的前置插件；Omni Toolbox 用于实时狩猎播报数据源，Lifestream 与 AetheryteLinkInChat 用于传送。");
        if (ImGui.BeginTable("##nhg_prerequisite_table", 3,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("插件");
            ImGui.TableSetupColumn("用途");
            ImGui.TableSetupColumn("状态", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableHeadersRow();
            foreach (var status in this.prerequisiteStatuses)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TextUnformatted(status.DisplayName);
                ImGui.TableSetColumnIndex(1);
                ImGui.TextWrapped(status.Purpose);
                ImGui.TableSetColumnIndex(2);
                var color = status.State switch
                {
                    PluginRequirementState.Enabled => new Vector4(0.45f, 0.85f, 0.6f, 1f),
                    PluginRequirementState.InstalledButDisabled => new Vector4(0.95f, 0.75f, 0.4f, 1f),
                    _ => new Vector4(0.95f, 0.45f, 0.45f, 1f),
                };
                var text = status.State switch
                {
                    PluginRequirementState.Enabled => "已启用",
                    PluginRequirementState.InstalledButDisabled => "已安装未启用",
                    _ => "未安装",
                };
                if (status.Version is not null) text += " v" + status.Version;
                ImGui.TextColored(color, text);
            }
            ImGui.EndTable();
        }
        ImGui.TextDisabled("状态每秒自动刷新。");
    }
}
