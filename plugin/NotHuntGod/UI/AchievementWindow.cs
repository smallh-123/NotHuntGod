using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace NotHuntGod.UI;

/// <summary>Hunt achievements monitor: completion, progress and persisted favourites.</summary>
public sealed class AchievementWindow : Window
{
    private readonly HuntAchievementService service;
    private bool onlyIncomplete;
    private Exception? drawError;

    public AchievementWindow(HuntAchievementService service)
        : base("成就监控###NotHuntGodAchievements")
    {
        this.service = service;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 380),
            MaximumSize = new Vector2(1080, 860),
        };
        this.Size = new Vector2(830, 620);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.Flags = ImGuiWindowFlags.NoCollapse;
    }

    public override void Draw()
    {
        if (this.drawError is not null)
        {
            ImGui.TextColored(Theme.Danger, "成就监控绘制出错：");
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
        }
        catch (Exception ex)
        {
            this.drawError = ex;
            Plugin.Log.Error(ex, "[我不是猎神] 成就监控窗口绘制异常");
        }
        finally
        {
            ImGui.PopStyleColor(styleCount);
        }
    }

    private void DrawCore()
    {
        var total = this.service.All.Count;
        var completed = this.service.CompletedCount;
        var percent = total == 0 ? 0 : completed * 100.0 / total;

        ImGui.TextColored(Theme.Gold, "狩猎成就监控");
        ImGui.SameLine();
        ImGui.TextDisabled($"已完成 {completed}/{total} · 完成度 {percent:0}% · 点数 {this.service.EarnedPoints}/{this.service.TotalPoints}");
        ImGui.TextWrapped("这里列出游戏「怪物狩猎」分类下的全部 67 个成就。点“收藏”后，它会同时显示在主界面和精简窗口。");

        if (total == 0)
        {
            ImGui.TextColored(Theme.Amber, "本地成就目录为空：请确认 Data/achievements.json 随插件一起安装。");
            return;
        }

        if (!this.service.CompletionLoaded)
        {
            ImGui.TextColored(Theme.Amber, "正在读取游戏内成就状态…请确认角色已登录；如一直未加载，稍候会自动重试。");
        }
        else if (this.service.AttemptedCount < this.service.All.Count(a => !this.service.IsCompleted(a.Id)) ||
                 this.service.PendingId is not null)
        {
            ImGui.TextDisabled($"正在读取各成就的完成度… 已请求 {this.service.AttemptedCount} 项（逐项读取中）");
        }
        if (!string.IsNullOrEmpty(this.service.LastKillNote))
            ImGui.TextColored(Theme.GoldSoft, $"最近检测到击杀：{this.service.LastKillNote} · 成就进度会自动刷新");

        if (ImGui.Checkbox("仅显示未完成", ref this.onlyIncomplete))
        {
            // just a view filter
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("刷新进度##nhg_achievement_refresh"))
            this.service.RequestProgressRefresh();
        ImGui.SameLine();
        ImGui.TextDisabled($"已收藏 {this.service.Favorites.Count()} 项 · 收藏会保存到配置");

        ImGui.Separator();
        var height = MathF.Max(160f, ImGui.GetContentRegionAvail().Y - 8f);
        if (ImGui.BeginChild("##nhg_achievement_list", new Vector2(0, height), false, ImGuiWindowFlags.None))
        {
            foreach (var achievement in this.service.All)
            {
                if (this.onlyIncomplete && this.service.IsCompleted(achievement.Id))
                    continue;

                ImGui.PushID((int)achievement.Id);
                var favorite = this.service.IsFavorite(achievement.Id);
                if (ImGui.SmallButton(favorite ? "★ 已收藏##fav" : "☆ 收藏##fav"))
                    this.service.ToggleFavorite(achievement.Id);
                ImGui.SameLine();
                ImGui.TextColored(this.service.IsCompleted(achievement.Id) ? Theme.Mint : Theme.Muted,
                    this.service.IsCompleted(achievement.Id) ? "已完成" : "未完成");
                ImGui.SameLine();
                ImGui.TextColored(Theme.Cream, achievement.Name);
                ImGui.SameLine();
                ImGui.TextDisabled($"· {achievement.Points} 点");
                ImGui.SameLine();
                ImGui.TextColored(Theme.GoldSoft, "完成度 " + this.service.ProgressLabel(achievement));
                ImGui.TextWrapped(achievement.Description);
                ImGui.Separator();
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }
}
