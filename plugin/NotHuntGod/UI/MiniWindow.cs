using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace NotHuntGod.UI;

/// <summary>
/// 精简模式：一个真正的小窗。隐藏主窗口的搜索、筛选、导航、设置等按钮，
/// 只留 S 存活摘要 + 符合主界面当前筛选的存活目击列表。筛选在共享的
/// HuntController 里，所以主界面设置的等阶 / 原大区 / 版本 / 搜索在这里继续生效。
/// </summary>
public sealed class MiniWindow : Window
{
    private readonly HuntController controller;
    private readonly LiveHuntClient live;
    private readonly Action openMain;
    private readonly Action<HuntEntry> openDetail;
    private Exception? drawError;

    public MiniWindow(HuntController controller, LiveHuntClient live, Action openMain, Action<HuntEntry> openDetail)
        : base("我不是猎神###NotHuntGodMini")
    {
        this.controller = controller;
        this.live = live;
        this.openMain = openMain;
        this.openDetail = openDetail;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(340, 170),
            MaximumSize = new Vector2(720, 900),
        };
        this.Size = new Vector2(420, 360);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.Flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar;
        this.BgAlpha = 0.98f;
    }

    public override void Draw()
    {
        if (this.drawError is not null)
        {
            ImGui.TextColored(Theme.Danger, "精简窗口绘制出错：");
            ImGui.TextWrapped(this.drawError.Message);
            if (ImGui.Button("重试"))
                this.drawError = null;
            return;
        }

        var styleCount = 0;
        void PushColor(ImGuiCol col, Vector4 color)
        {
            ImGui.PushStyleColor(col, color);
            styleCount++;
        }

        PushColor(ImGuiCol.Text, Theme.Text);
        PushColor(ImGuiCol.ChildBg, Theme.WithAlpha(Theme.PanelDeep, 0.55f));
        PushColor(ImGuiCol.Button, Theme.PanelHover);
        PushColor(ImGuiCol.ButtonHovered, Theme.Panel);
        PushColor(ImGuiCol.ButtonActive, Theme.Gold);
        PushColor(ImGuiCol.Separator, Theme.WithAlpha(Theme.Line, 0.8f));

        try
        {
            this.DrawCore();
            this.DrawAchievementGreeting();
        }
        catch (Exception ex)
        {
            this.drawError = ex;
            Plugin.Log.Error(ex, "[我不是猎神] 精简窗口绘制异常");
        }
        finally
        {
            ImGui.PopStyleColor(styleCount);
        }
    }

    private void DrawCore()
    {
        var status = this.live.GetStatus();
        var (_, _, _, wait, _, _, ready) = this.controller.SummarizeSClass();
        var rows = this.BuildRows();

        ImGui.TextColored(Theme.Gold, "◆ 我不是猎神");
        ImGui.SameLine();
        ImGui.TextDisabled("精简");
        ImGui.SameLine();
        if (ImGui.SmallButton("一键招募##nhg_mini_recruit"))
        {
            Plugin.Recruit.Begin(out var recruitMessage);
            Plugin.ChatGui.Print("[我不是猎神] " + recruitMessage);
        }
        if (Plugin.PartyLeave.ButtonVisible)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("一键退队##nhg_mini_leave"))
            {
                Plugin.PartyLeave.Begin(out var leaveMessage);
                Plugin.ChatGui.Print("[我不是猎神] " + leaveMessage);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("立刻退出当前队伍（不会解散队伍）。队长正在招募时会先结束招募再退队。");
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("设为固定点位##nhg_mini_set_wait_point"))
        {
            Plugin.WaitPoints.TryRecordNearby(this.controller.AllLiveSightings, this.controller.CurrentWorldId,
                out var waitPointMessage);
            Plugin.ChatGui.Print("[我不是猎神] " + waitPointMessage);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("当附近有存活的 S / SS 时，把当前位置记录为离你最近的对应刷新点的固定等待点位。SS小怪、A、B 级不使用点位库。");
        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 12f, ImGui.GetWindowWidth() - 72f));
        if (ImGui.SmallButton("主界面##nhg_mini_main"))
            this.openMain();

        var favorites = Plugin.Achievements.Favorites.ToList();
        if (favorites.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.GoldSoft);
            foreach (var achievement in favorites)
                ImGui.TextUnformatted("★ " + Plugin.Achievements.CompactLabel(achievement));
            ImGui.PopStyleColor();
        }

        ImGui.TextColored(Theme.GoldSoft, $"S 存活 {ready + wait}");
        var filter = this.DescribeFilters();
        var updated = status.LastSuccess is DateTimeOffset last
            ? last.ToLocalTime().ToString("HH:mm:ss")
            : "未成功";
        ImGui.TextDisabled($"显示 {rows.Count} 条" + (filter.Length > 0 ? " · 筛选 " + filter : string.Empty) + $" · 更新 {updated}");
        if (status.State == LiveFeedState.Error)
            ImGui.TextColored(Theme.Amber, "刷新失败，保留上次数据（点主界面“立即刷新”重试）");
        ImGui.Separator();

        var visible = ImGui.BeginChild("##nhg_mini_list", new Vector2(0, 0), false, ImGuiWindowFlags.None);
        if (visible)
        {
            if (rows.Count == 0)
                this.DrawEmpty(rows.Count);
            else
                this.DrawRows(rows);
        }
        ImGui.EndChild();
    }

    private void DrawAchievementGreeting()
    {
        // 「金曦S级精英杀手3」completed: bright pink greeting in the mini window's title bar.
        if (!Plugin.Achievements.IsCompleted(3536u)) return;
        const string greeting = "欢迎《死亡从天而降》大人庇临";
        var style = ImGui.GetStyle();
        var pos = ImGui.GetWindowPos();
        var titleWidth = ImGui.CalcTextSize("我不是猎神").X;
        var start = new Vector2(pos.X + style.WindowPadding.X + titleWidth + 12f, pos.Y + style.FramePadding.Y);
        var endX = pos.X + ImGui.GetWindowWidth() - 36f;
        if (endX - start.X < 24f) return;

        var drawList = ImGui.GetForegroundDrawList();
        drawList.PushClipRect(start, new Vector2(endX, pos.Y + ImGui.GetFrameHeight()), true);
        drawList.AddText(start, Theme.U32(Theme.Hex("#FF69B4")), greeting);
        drawList.PopClipRect();
    }

    private List<LiveSighting> BuildRows()
    {
        var rows = this.controller.FilterMiniSightings();

        // S 级优先，再按存活；去不了的 S 类不在精简窗显示。同组内最新上报在前。
        return rows
            .OrderBy(s => HuntController.IsSClassRank(s.Rank) ? (int)this.controller.ReachSighting(s).Group : 10)
            .ThenByDescending(s => s.LastUpdatedMs)
            .ToList();
    }

    private string DescribeFilters()
    {
        var parts = new List<string>();
        if (this.controller.LiveRanks.Count > 0)
            parts.Add(string.Join("/", this.controller.LiveRanks.OrderBy(r => r, StringComparer.Ordinal).Select(HuntController.RankLabel)));
        if (this.controller.LiveVersions.Count > 0)
            parts.Add(string.Join("/", this.controller.LiveVersions.OrderBy(v => v, StringComparer.Ordinal)));
        if (!string.IsNullOrWhiteSpace(this.controller.LiveSearch)) parts.Add("“" + this.controller.LiveSearch.Trim() + "”");
        return string.Join(" · ", parts);
    }

    private void DrawEmpty(int count)
    {
        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, this.controller.AllLiveSightings.Count == 0
            ? "本轮平台没有存活目击"
            : "没有符合当前筛选的存活目击");
        if (this.controller.AllLiveSightings.Count == 0)
            ImGui.TextWrapped("数据来自 Omni 狩猎播报，事件推送后自动更新。");
        if (ImGui.Button("回主界面##nhg_mini_empty_main"))
            this.openMain();
    }

    private void DrawRows(List<LiveSighting> rows)
    {
        var dl = ImGui.GetWindowDrawList();
        var width = MathF.Max(240f, ImGui.GetContentRegionAvail().X - 14f);
        var origin = ImGui.GetCursorScreenPos();
        const float rowHeight = 26f;
        const float gap = 2f;

        for (var i = 0; i < rows.Count; i++)
        {
            var s = rows[i];
            var min = new Vector2(origin.X, origin.Y + i * (rowHeight + gap));
            var max = min + new Vector2(width, rowHeight);
            ImGui.SetCursorScreenPos(min);
            ImGui.PushID("nhg_mini_row_" + i + "_" + s.RawId + "_" + s.WorldId);
            var clicked = ImGui.InvisibleButton("##row", new Vector2(width, rowHeight));
            var hovered = ImGui.IsItemHovered();
            var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);

            if (hovered)
                dl.AddRectFilled(min, max, Theme.U32(Theme.PanelHover, 0.92f), 4f);

            var y = min.Y + (rowHeight - ImGui.GetTextLineHeight()) / 2f;
            const float badgeWidth = 28f;
            const float hpWidth = 54f;
            var worldWidth = MathF.Min(100f, width * 0.24f);
            var stateWidth = MathF.Min(92f, width * 0.24f);
            var nameWidth = MathF.Max(40f, width - badgeWidth - worldWidth - stateWidth - hpWidth - 10f);

            // compact rank badge: SSMinion uses its recognizable short form in the tiny badge
            var badgeLabel = s.Rank == "SSMinion" ? "小怪" : s.Rank;
            var badgeMin = new Vector2(min.X + 2f, min.Y + (rowHeight - 18f) / 2f);
            var badgeMax = badgeMin + new Vector2(badgeWidth - 2f, 18f);
            dl.AddRectFilled(badgeMin, badgeMax, Theme.U32(RankColor(s.Rank)), 4f);
            var badgeSize = ImGui.CalcTextSize(badgeLabel);
            dl.AddText(new Vector2(badgeMin.X + (badgeWidth - 2f - badgeSize.X) / 2f, badgeMin.Y + (18f - badgeSize.Y) / 2f - 1f),
                Theme.U32(Theme.PanelDeep), badgeLabel);

            var x = min.X + badgeWidth;
            var hunt = this.controller.FindHuntBySonarId(s.RawId);
            var reach = HuntController.IsSClassRank(s.Rank) ? this.controller.ReachSighting(s) : null;
            var name = string.IsNullOrWhiteSpace(s.Name)
                ? (this.controller.Mobs.TryGet(s.RawId, out var mobName) ? mobName.Name : "—")
                : s.Name;
            dl.AddText(new Vector2(x, y), Theme.U32(Theme.Hex("#FFF4DF")), FitText(name, nameWidth));
            x += nameWidth;

            var world = s.World?.Name ?? s.WorldName.Trim();
            dl.AddText(new Vector2(x, y), Theme.U32(Theme.Muted), FitText(world, worldWidth));
            x += worldWidth;
            var territory = string.IsNullOrWhiteSpace(s.TerritoryName)
                ? (this.controller.Mobs.TryGet(s.RawId, out var mobTerritory) ? mobTerritory.TerritoryName : string.Empty)
                : s.TerritoryName;

            dl.AddText(new Vector2(x, y),
                Theme.U32(reach is null ? Theme.Muted : Theme.ReachColor(reach.Kind)),
                FitText(reach?.Label ?? "存活", stateWidth));
            x += stateWidth;

            var lowHp = s.Progress is > 0 and < 30;
            dl.AddText(new Vector2(x + 2f, y), Theme.U32(lowHp ? Theme.Danger : Theme.Text), $"HP {s.Progress}%");

            var target = this.controller.TravelTarget(s);
            if (clicked)
                Plugin.Travel.TravelTo(this.controller.CurrentWorld, target, out _);
            if (rightClicked)
            {
                if (ImGui.GetIO().KeyShift)
                {
                    if (hunt is not null) this.openDetail(hunt);
                }
                else
                {
                    Plugin.EchoHunt(s.Rank, name, s.Progress, target.TerritoryName, target.WorldName,
                        target.TerritoryTypeId, target.MapId, target.X, target.Y);
                }
            }

            if (hovered)
            {
                var tip = $"{HuntController.RankLabel(s.Rank)} · {name}\n{world} · {(string.IsNullOrWhiteSpace(territory) ? "—" : territory)}\n" +
                          $"X:{s.X:0.0} Y:{s.Y:0.0} · 剩余血量 {s.Progress}%\n";
                if (reach is not null)
                    tip += $"{reach.Label}：{reach.Reason}\n";
                tip += "左键：最近以太之晶传送 · 右键：默语坐标链接" +
                       (hunt is not null ? " · Shift+右键：打开详情并切回主界面" : string.Empty);
                ImGui.SetTooltip(tip);
            }

            ImGui.PopID();
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + rows.Count * (rowHeight + gap)));
        ImGui.Dummy(new Vector2(1, 1));
    }

    private static Vector4 RankColor(string rank) => rank switch
    {
        "S" => Theme.Gold,
        "A" => Theme.Mint,
        "B" => Theme.Sky,
        "SS" => Theme.Violet,
        "SSMinion" => Theme.Hex("#F2A8B8"),
        _ => Theme.Inactive,
    };

    private static string FitText(string text, float maxWidth)
    {
        if (ImGui.CalcTextSize(text).X <= maxWidth)
            return text;
        var trimmed = text;
        while (trimmed.Length > 1 && ImGui.CalcTextSize(trimmed + "…").X > maxWidth)
            trimmed = trimmed[..^1];
        return trimmed + "…";
    }
}
