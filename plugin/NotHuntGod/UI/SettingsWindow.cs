using System.Numerics;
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
        ImGui.TextColored(Theme.Gold, "我不是猎神 · 实时快照版 v0.1.17");
        ImGui.TextDisabled("逆转时间，重启狩猎");
        ImGui.Separator();

        if (!ImGui.BeginTabBar("##nhg_settings_tabs"))
            return;

        this.DrawConditionsTab();
        this.DrawAppearanceTab();
        this.DrawRelayTab();
        this.DrawAboutTab();

        ImGui.EndTabBar();
    }

    private void DrawConditionsTab()
    {
        if (!ImGui.BeginTabItem("出发条件"))
            return;

        ImGui.Spacing();
        ImGui.TextUnformatted("这些条件会立刻重算“可去 / 待确认 / 去不了”，不影响“暂无情报”。");
        ImGui.Spacing();

        var crossDc = this.controller.CrossDcAllowed;
        if (ImGui.Checkbox("允许跨大区远行", ref crossDc))
            this.controller.ToggleCrossDc(crossDc);
        ImGui.TextWrapped("默认关闭。开启后，跨大区的存活 S 级会按跨区路线重新判定。平台不提供跨区排队或耗时，因此不估算这些数字。");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Theme.GoldSoft, "当前新鲜度阈值（按原型设计）");
        ImGui.BulletText("同服：90 秒内有确认；跨服：75 秒内；跨区：60 秒内。");
        ImGui.BulletText("平台不提供排队时间，所以判定只看“世界 / 大区 + 新鲜度 + 出发条件”。");
        ImGui.BulletText("“可去”只是按最后已知信息判断，不是游戏官方承诺；不显示假的剩余击杀时间。");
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
        ImGui.TextWrapped("在线数据：公开实时快照。");
        ImGui.PopStyleColor();
        ImGui.Spacing();
        var status = this.live.GetStatus();
        ImGui.BulletText($"状态：{status.Message}");
        ImGui.BulletText("上次成功：" + (status.LastSuccess is DateTimeOffset last ? last.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "尚未成功"));
        ImGui.BulletText($"当前判定位置：{this.controller.CurrentWorld} · {this.controller.CurrentDc}");
        ImGui.BulletText($"全量 S 级图鉴：{this.controller.Hunts.Count} 只（常规 S 级 47 只）");
        ImGui.BulletText($"当前存活：{this.controller.Hunts.Count(h => h.Active)} 只；其余显示“暂无情报”");
        ImGui.Spacing();
        if (ImGui.Button("立即刷新实时快照"))
            this.live.RequestRefresh();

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
        ImGui.TextWrapped("逆转时间，重启狩猎");
        ImGui.EndGroup();
        ImGui.EndTabItem();
    }
}
