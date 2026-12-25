using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace NotHuntGod.UI;

/// <summary>The former in-main SS / SS-minion page, now opened from its own top-bar window.</summary>
public sealed class SsWindow : Window
{
    private readonly HuntController controller;
    private readonly LiveHuntClient live;

    public SsWindow(HuntController controller, LiveHuntClient live)
        : base("SS / SS 小怪###NotHuntGodSs")
    {
        this.controller = controller;
        this.live = live;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(580, 360),
            MaximumSize = new Vector2(1100, 900),
        };
        this.Size = new Vector2(720, 560);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.Flags = ImGuiWindowFlags.NoCollapse;
    }

    public override void Draw()
    {
        try
        {
            this.DrawCore();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[我不是猎神] SS / SS 小怪窗口绘制异常");
            ImGui.TextColored(Theme.Danger, "SS / SS 小怪窗口绘制异常，已记录到日志。");
            ImGui.TextWrapped(ex.Message);
        }
    }

    private void DrawCore()
    {
        var catalog = this.controller.Mobs.All
            .Where(m => m.Rank is "SS" or "SSMinion")
            .OrderBy(m => m.Patch)
            .ThenBy(m => m.Rank == "SS" ? 0 : 1)
            .ThenBy(m => m.Id)
            .ToList();
        var liveSs = this.controller.AllLiveSightings
            .Where(s => s.Rank is "SS" or "SSMinion")
            .ToList();
        var history = this.live.GetSsHistory();
        var updated = this.live.GetStatus().LastSuccess is DateTimeOffset last
            ? last.ToLocalTime().ToString("HH:mm:ss")
            : "尚未成功";

        ImGui.TextColored(Theme.Gold, "SS 级 · SS 小怪");
        ImGui.SameLine();
        ImGui.TextDisabled("不在 47 只常规 S 怪图鉴里；存活时也会出现在主界面实时列表。");
        ImGui.TextDisabled($"当前 live 快照：SS / SS 小怪存活 {liveSs.Count} 条 · 最近记录来自 Omni 狩猎播报 · 快照更新于 {updated}");
        if (ImGui.SmallButton("请求 Omni 刷新狩猎快照"))
            this.live.RequestRefresh();
        ImGui.Separator();

        var height = MathF.Max(180f, ImGui.GetContentRegionAvail().Y - 12f);
        var visible = ImGui.BeginChild("##nhg_ss_list", new Vector2(0, height), false, ImGuiWindowFlags.None);
        if (visible)
        {
            if (liveSs.Count == 0)
                ImGui.TextColored(Theme.Amber, "平台当前快照没有存活 SS / SS 小怪；这两类只会短暂出现，出现时会自动进入实时列表。");

            foreach (var mob in catalog)
            {
                var current = liveSs.Where(s => s.RawId == mob.Id).OrderByDescending(s => s.LastUpdatedMs).ToList();
                var latest = history.Where(h => h.RawId == mob.Id).OrderByDescending(h => h.LastUpdatedMs).FirstOrDefault();
                ImGui.TextColored(RankColor(mob.Rank), $"● {HuntController.RankLabel(mob.Rank)}");
                ImGui.SameLine();
                ImGui.TextColored(Theme.Cream, mob.Name);
                ImGui.SameLine();
                ImGui.TextDisabled($"· {HuntController.PatchLabel(mob.Patch)} · {PatchExpansion(mob.Patch)}");

                if (current.Count > 0)
                {
                    foreach (var sighting in current)
                    {
                        var world = sighting.World?.Name ?? sighting.WorldName;
                        var age = Math.Max(0, (DateTimeOffset.UtcNow - sighting.LastUpdated).TotalSeconds);
                        ImGui.BulletText(FormattableString.Invariant(
                            $"存活 · {world} · X:{sighting.X:0.0} Y:{sighting.Y:0.0} · HP {sighting.Progress}% · {HuntController.FmtAgo(age)}"));
                    }
                }
                else
                {
                    ImGui.TextDisabled("  当前快照没有存活目击。");
                }

                if (latest is not null)
                {
                    var reason = latest.EndedReason switch
                    {
                        "killed" => "已击杀",
                        "missing" => "停止上报",
                        _ => latest.IsFinished ? "已结束" : "存活",
                    };
                    var age = Math.Max(0, (DateTimeOffset.UtcNow - latest.LastUpdated).TotalSeconds);
                    ImGui.TextDisabled(FormattableString.Invariant(
                        $"  最近记录：{latest.World?.Name ?? latest.WorldName} · X:{latest.X:0.0} Y:{latest.Y:0.0} · {reason} · {HuntController.FmtAgo(age)}"));
                }
                else
                {
                    ImGui.TextDisabled("  最近记录：正在获取，或平台暂无记录。");
                }

                ImGui.Separator();
            }
        }
        ImGui.EndChild();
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

    private static string PatchExpansion(int patch) => patch switch
    {
        2 => "重生之境",
        3 => "苍穹之禁城",
        4 => "红莲之狂潮",
        5 => "暗影之逆焰",
        6 => "晓月之终途",
        7 => "金曦之遗辉",
        _ => "—",
    };
}
