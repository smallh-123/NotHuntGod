using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace NotHuntGod.UI;

/// <summary>
/// The v0.1.17 hunting desktop: an ImGui port of the HTML prototype with the
/// same 47-entry catalog, now populated by the public Garland Nest snapshot.
/// It only reads; there is no outgoing report or self-hosted relay.
/// </summary>
public sealed class MainWindow : Window
{
    private const float TileGap = 6f;
    private const float DrawerWidth = 370f;

    private readonly HuntController controller;
    private readonly HuntIcons icons;
    private readonly SettingsWindow settingsWindow;
    private readonly LiveHuntClient live;
    private readonly Action openMini;
    private readonly Action openAchievements;

    private static readonly (string Value, string Label)[] LiveRankOptions =
    [
        ("all", "全部"), ("S", "S（含 SS / SS 小怪）"), ("A", "A"), ("B", "B"),
    ];

    private static readonly (string Value, string Label)[] LiveVersionOptions =
    [
        ("all", "全部"), ("2.0", "2.0"), ("3.0", "3.0"), ("4.0", "4.0"), ("5.0", "5.0"), ("6.0", "6.0"), ("7.0", "7.0"),
    ];

    private string searchBuffer = string.Empty;
    private string viewMode = "live";
    private string liveSearchBuffer = string.Empty;
    private string message = string.Empty;
    private DateTimeOffset messageUntil = DateTimeOffset.MinValue;
    private Exception? drawError;

    public MainWindow(HuntController controller, HuntIcons icons, SettingsWindow settingsWindow, LiveHuntClient live, Action openMini, Action openAchievements)
        : base("我不是猎神###NotHuntGodMain")
    {
        this.controller = controller;
        this.icons = icons;
        this.settingsWindow = settingsWindow;
        this.live = live;
        this.openMini = openMini;
        this.openAchievements = openAchievements;
        this.searchBuffer = controller.Search;

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(960, 620),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        this.Size = new Vector2(1240, 840);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.Flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar;
        this.BgAlpha = 0.98f;
    }

    public override void Draw()
    {
        if (this.drawError is not null)
        {
            ImGui.TextColored(Theme.Danger, "主窗口绘制出错，已暂停渲染：");
            ImGui.TextWrapped(this.drawError.ToString());
            if (ImGui.Button("重试"))
                this.drawError = null;
            return;
        }

        try
        {
            this.DrawCore();
        }
        catch (Exception ex)
        {
            this.drawError = ex;
            Plugin.Log.Error(ex, "[我不是猎神] 主窗口绘制异常");
        }
    }

    private void DrawCore()
    {
        var styleCount = 0;
        void PushColor(ImGuiCol col, Vector4 color)
        {
            ImGui.PushStyleColor(col, color);
            styleCount++;
        }

        PushColor(ImGuiCol.Text, Theme.Text);
        PushColor(ImGuiCol.ChildBg, Theme.WithAlpha(Theme.PanelDeep, 0.55f));
        PushColor(ImGuiCol.PopupBg, Theme.Panel);
        PushColor(ImGuiCol.FrameBg, Theme.PanelDeep);
        PushColor(ImGuiCol.FrameBgHovered, Theme.PanelHover);
        PushColor(ImGuiCol.FrameBgActive, Theme.Panel);
        PushColor(ImGuiCol.Button, Theme.PanelHover);
        PushColor(ImGuiCol.ButtonHovered, Theme.Panel);
        PushColor(ImGuiCol.ButtonActive, Theme.Gold);
        PushColor(ImGuiCol.Header, Theme.WithAlpha(Theme.Gold, 0.16f));
        PushColor(ImGuiCol.HeaderHovered, Theme.WithAlpha(Theme.Gold, 0.22f));
        PushColor(ImGuiCol.HeaderActive, Theme.WithAlpha(Theme.Gold, 0.3f));
        PushColor(ImGuiCol.Separator, Theme.WithAlpha(Theme.Line, 0.8f));
        PushColor(ImGuiCol.Border, Theme.Line);

        try
        {
            this.searchBuffer = this.controller.Search;
            this.DrawTopBar();
            this.DrawAchievementFavorites();
            this.DrawViewBar();

            if (this.viewMode == "live")
            {
                this.DrawLiveView();
                this.DrawFooter();
                return;
            }

            if (this.viewMode == "ss")
            {
                this.DrawSsView();
                this.DrawFooter();
                return;
            }

            this.DrawHero();
            this.DrawTabsAndToolbar();
            var vm = this.controller.BuildView();
            this.DrawFilterChips(vm);
            this.DrawMainArea(vm);
            this.DrawFooter();
        }
        finally
        {
            ImGui.PopStyleColor(styleCount);
        }
    }

    private void DrawTopBar()
    {
        ImGui.TextColored(Theme.Gold, "◆ 我不是猎神");
        ImGui.SameLine();
        ImGui.TextDisabled("逆转时间，重启狩猎");

        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 16f, ImGui.GetWindowWidth() - 585f));
        if (ImGui.Button("出发条件"))
            ImGui.OpenPopup("##nhg_conditions");
        ImGui.SameLine();
        if (ImGui.Button("出现提示"))
            ImGui.OpenPopup("##nhg_alerts");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("选择等阶 / 版本；只对第一次出现在实时快照里的狩猎怪发出提示。");
        ImGui.SameLine();
        if (ImGui.Button("立即刷新"))
        {
            this.live.RequestRefresh();
            this.SetMessage("已请求刷新实时快照（每 5 秒也会自动刷新）。");
        }
        ImGui.SameLine();
        if (ImGui.Button("精简模式"))
            this.openMini();
        ImGui.SameLine();
        if (ImGui.Button("成就监控"))
            this.openAchievements();
        ImGui.SameLine();
        if (ImGui.Button("设置"))
            this.settingsWindow.IsOpen = true;

        if (ImGui.BeginPopup("##nhg_conditions"))
        {
            ImGui.TextColored(Theme.GoldSoft, "出发条件（即时重算可去）");
            ImGui.Separator();

            var crossDc = this.controller.CrossDcAllowed;
            if (ImGui.Checkbox("允许跨大区远行", ref crossDc))
                this.controller.ToggleCrossDc(crossDc);
            ImGui.TextWrapped("默认关闭。开启后，跨大区的存活 S 级会按跨区路线重新判定。");

            ImGui.Separator();
            ImGui.TextDisabled("存活状态来自实时快照（5 秒轮询），不是模拟数据。");
            ImGui.EndPopup();
        }
        if (ImGui.BeginPopup("##nhg_alerts"))
        {
            this.DrawAlertsPopup();
            ImGui.EndPopup();
        }

        ImGui.Separator();
    }

    private void DrawAlertsPopup()
    {
        var config = Plugin.Alerts.Config;
        ImGui.TextColored(Theme.GoldSoft, "出现提示");
        ImGui.TextDisabled("只对第一次出现在实时快照里的狩猎怪提示一次；后续轮询仍在场不会重复。");
        ImGui.Spacing();

        var alertsEnabled = config.HuntAlertsEnabled;
        if (ImGui.Checkbox("启用出现提示", ref alertsEnabled))
        {
            config.HuntAlertsEnabled = alertsEnabled;
            config.Save();
        }

        ImGui.Spacing();
        ImGui.TextDisabled("等阶（未选 = 全部）");
        foreach (var (value, label) in LiveRankOptions)
        {
            if (value != "all") ImGui.SameLine();
            var active = value == "all" ? config.HuntAlertRanks.Count == 0 : config.HuntAlertRanks.Contains(value);
            if (!this.PillButton(label, active, "nhg_alert_rank_" + value, Theme.Gold)) continue;
            ToggleAlertFilter(config.HuntAlertRanks, value);
            config.Save();
        }

        ImGui.TextDisabled("版本（未选 = 全部）");
        foreach (var (value, label) in LiveVersionOptions)
        {
            if (value != "all") ImGui.SameLine();
            var active = value == "all" ? config.HuntAlertVersions.Count == 0 : config.HuntAlertVersions.Contains(value);
            if (!this.PillButton(label, active, "nhg_alert_version_" + value, Theme.Gold)) continue;
            ToggleAlertFilter(config.HuntAlertVersions, value);
            config.Save();
        }

        ImGui.Spacing();
        var soundEnabled = config.HuntAlertSoundEnabled;
        if (ImGui.Checkbox("游戏内提示音（se）", ref soundEnabled))
        {
            config.HuntAlertSoundEnabled = soundEnabled;
            config.Save();
        }
        if (ImGui.BeginCombo("##nhg_alert_sound_choice", HuntAlertService.SoundLabel(config.HuntAlertSoundId)))
        {
            for (var id = HuntAlertService.MinSoundId; id <= HuntAlertService.MaxSoundId; id++)
            {
                if (ImGui.Selectable(HuntAlertService.SoundLabel(id) + "##nhg_alert_sound_" + id, config.HuntAlertSoundId == id))
                {
                    config.HuntAlertSoundId = id;
                    config.Save();
                }
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("试听"))
            Plugin.Alerts.PlaySound(config.HuntAlertSoundId);
        ImGui.TextDisabled("se.1–se.16 可选，试听使用游戏当前音效音量。");

        ImGui.Spacing();
        var toastEnabled = config.HuntAlertToastEnabled;
        if (ImGui.Checkbox("Windows 通知栏提示", ref toastEnabled))
        {
            config.HuntAlertToastEnabled = toastEnabled;
            config.Save();
        }
        ImGui.TextDisabled("通知内容：等阶 · 名字 · 版本 · 服务器 · 区域。");

        if (!string.IsNullOrEmpty(Plugin.Alerts.LastAlert))
        {
            ImGui.Spacing();
            ImGui.TextDisabled("最近提示：" + Plugin.Alerts.LastAlert);
        }
        if (config.HuntAlertsEnabled && !config.HuntAlertSoundEnabled && !config.HuntAlertToastEnabled)
            ImGui.TextColored(Theme.Amber, "提示音与 Windows 通知都未勾选，出现时不会发出提示。");
    }

    private static void ToggleAlertFilter(List<string> values, string value)
    {
        if (value == "all")
        {
            values.Clear();
            return;
        }
        if (!values.Remove(value)) values.Add(value);
    }

    private void DrawAchievementFavorites()
    {
        var favorites = Plugin.Achievements.Favorites.ToList();
        if (favorites.Count == 0)
            return;
        var text = "★ 收藏成就：" + string.Join("  ·  ", favorites.Select(a => Plugin.Achievements.CompactLabel(a)));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.GoldSoft);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private void DrawHero()
    {
        var (same, dc, xdc, wait, blocked, inactive, ready) = this.controller.Summarize();
        ImGui.TextColored(Theme.Gold, $"S 级图鉴 · 全量 {this.controller.Hunts.Count} 只");

        ImGui.SetWindowFontScale(1.55f);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cream);
        ImGui.TextUnformatted($"{ready} 只现在可去");
        ImGui.PopStyleColor();
        ImGui.SetWindowFontScale(1.0f);

        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, $"同服直达 {same}  ·  跨服可达 {dc}" + (xdc > 0 ? $"  ·  跨区可达 {xdc}" : string.Empty) +
                                        $"  ·  待确认 {wait}  ·  去不了 {blocked}  ·  暂无情报 {inactive}");
        var worldNote = this.controller.CurrentWorldFromGame
            ? $"{this.controller.CurrentWorld} · {this.controller.CurrentDc}"
            : $"{this.controller.CurrentWorld} · {this.controller.CurrentDc}（未检测到角色，暂按此判定）";
        ImGui.TextDisabled($"我在 {worldNote} · 可去只依据新鲜度，平台不提供 ETA，不编倒计时。");
    }

    private void DrawViewBar()
    {
        if (this.PillButton("实时列表", this.viewMode == "live", "nhg_view_live", Theme.Gold))
            this.viewMode = "live";
        ImGui.SameLine();
        if (this.PillButton("S 级图鉴", this.viewMode == "codex", "nhg_view_codex", Theme.Gold))
            this.viewMode = "codex";
        ImGui.SameLine();
        if (this.PillButton("SS / SS 小怪", this.viewMode == "ss", "nhg_view_ss", Theme.Gold))
            this.viewMode = "ss";
        ImGui.SameLine();
        ImGui.TextDisabled(this.viewMode switch
        {
            "live" => "可按等阶 / 版本组合筛选。",
            "ss" => "SS 级 / SS 小怪 6 只资料与平台最近记录；存活时也出现在实时列表。",
            _ => "全量 47 只 S 级桌面；暂无情报也保留在图鉴里。",
        });
        ImGui.Separator();
    }

    private void DrawSsView()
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
        ImGui.TextDisabled("不在 47 只常规 S 图鉴里；只在平台有存活记录时出现在实时列表，这里保留 6 只资料与最近记录。");
        ImGui.TextDisabled($"当前 live 快照：SS / SS 小怪存活 {liveSs.Count} 条 · 最近记录每 30 秒刷新 · 快照更新于 {updated}");
        if (ImGui.SmallButton("刷新 SS / SS 小怪最近记录"))
            this.live.RequestRefresh();
        ImGui.Separator();

        var height = MathF.Max(180f, ImGui.GetContentRegionAvail().Y - 52f);
        var visible = ImGui.BeginChild("##nhg_ss_list", new Vector2(0, height), false, ImGuiWindowFlags.None);
        if (visible)
        {
            if (liveSs.Count == 0)
                ImGui.TextColored(Theme.Amber, "平台当前快照没有存活 SS / SS 小怪；这两类只会短暂出现，出现时会自动进入“实时列表”。");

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

    private void DrawLiveView()
    {
        var status = this.live.GetStatus();
        var all = this.controller.AllLiveSightings;
        var updated = status.LastSuccess is DateTimeOffset last
            ? last.ToLocalTime().ToString("MM/dd HH:mm:ss")
            : "尚未成功";
        ImGui.TextColored(Theme.Gold, "实时狩猎 · 实时列表");
        ImGui.SameLine();
        ImGui.TextDisabled($"更新于 {updated} · 5 秒轮询");

        var (_, _, _, wait, blocked, _, ready) = this.controller.SummarizeSClass();
        ImGui.TextDisabled($"S 类（含 SS / SS 小怪）：可去 {ready} · 待确认 {wait} · 去不了 {blocked}");
        if (status.State == LiveFeedState.Error)
            ImGui.TextColored(Theme.Amber, status.Message + "（保留上次成功数据，稍后重试）");
        ImGui.Spacing();

        ImGui.TextDisabled("等阶");
        var liveRanks = this.controller.LiveRanks;
        foreach (var (value, label) in LiveRankOptions)
        {
            ImGui.SameLine();
            var active = value == "all" ? liveRanks.Count == 0 : liveRanks.Contains(value);
            if (this.PillButton(label, active, "nhg_live_rank_" + value, Theme.Gold))
                ToggleMultiFilter(liveRanks, value);
        }

        ImGui.TextDisabled("版本");
        var liveVersions = this.controller.LiveVersions;
        foreach (var (value, label) in LiveVersionOptions)
        {
            ImGui.SameLine();
            var active = value == "all" ? liveVersions.Count == 0 : liveVersions.Contains(value);
            if (this.PillButton(label, active, "nhg_live_version_" + value, Theme.Gold))
                ToggleMultiFilter(liveVersions, value);
        }

        ImGui.Spacing();
        this.liveSearchBuffer = this.controller.LiveSearch;
        ImGui.SetNextItemWidth(260f);
        if (ImGui.InputTextWithHint("##nhg_live_search", "搜索怪物名、服务器、地图…", ref this.liveSearchBuffer, 80))
            this.controller.LiveSearch = this.liveSearchBuffer;
        if (!string.IsNullOrEmpty(this.liveSearchBuffer))
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("清空搜索##nhg_live_search_clear"))
            {
                this.liveSearchBuffer = string.Empty;
                this.controller.LiveSearch = string.Empty;
            }
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("清空筛选##nhg_live_filter_clear"))
            this.ClearLiveFilters();

        var rows = this.BuildFilteredLiveRows();
        ImGui.SameLine();
        ImGui.TextDisabled($"显示 {rows.Count} / {all.Count} 条 · 按最后上报时间从新到旧 · 左键=默语坐标+最近以太之晶，右键=详情");
        ImGui.Spacing();
        this.DrawLiveTable(rows);
    }

    private List<LiveSighting> BuildFilteredLiveRows()
        => this.controller.FilterLiveSightings(this.controller.LiveSearch);

    private void ClearLiveFilters()
    {
        this.controller.LiveRanks.Clear();
        this.controller.LiveDcs.Clear();
        this.controller.LiveVersions.Clear();
        this.controller.LiveSearch = string.Empty;
        this.liveSearchBuffer = string.Empty;
    }

    private static void ToggleMultiFilter(HashSet<string> values, string value)
    {
        if (value == "all")
        {
            values.Clear();
            return;
        }
        if (!values.Add(value))
            values.Remove(value);
    }

    private void DrawLiveTable(List<LiveSighting> rows)
    {
        var height = MathF.Max(170f, ImGui.GetContentRegionAvail().Y - 52f);
        var visible = ImGui.BeginChild("##nhg_live_table_area", new Vector2(0, height), false, ImGuiWindowFlags.None);
        if (visible)
        {
            if (rows.Count == 0)
            {
                var onlySpecial = this.controller.LiveRanks.Count > 0 &&
                                  this.controller.LiveRanks.All(r => r is "SS" or "SSMinion");
                ImGui.Spacing();
                ImGui.TextColored(Theme.GoldSoft, onlySpecial
                    ? "平台本轮没有存活的 SS / SS 小怪"
                    : this.controller.AllLiveSightings.Count == 0
                        ? "平台本轮没有返回任何存活目击"
                        : "没有符合筛选条件的存活目击");
                ImGui.TextWrapped(onlySpecial
                    ? "SS / SS 小怪只会短暂存活；有存活记录时会自动进入实时列表。顶部“SS / SS 小怪”页始终保留 6 只资料和平台最近记录。"
                    : this.controller.AllLiveSightings.Count == 0
                        ? "快照只显示当前仍在场的目标；S 级暂无目击仍然保留在 S 级图鉴的 47 只里。平台每 5 秒刷新，也可以点“立即刷新”。"
                        : "把等阶 / 版本改成“全部”，或清空搜索。筛选只作用于实时列表，不影响 S 级图鉴。");
                if (ImGui.Button("清空筛选"))
                    this.ClearLiveFilters();
                ImGui.SameLine();
                if (onlySpecial)
                {
                    if (ImGui.Button("查看 SS / SS 小怪"))
                        this.viewMode = "ss";
                }
                else if (ImGui.Button("打开 S 级图鉴"))
                {
                    this.viewMode = "codex";
                }
            }
            else
            {
                this.DrawLiveRows(rows);
            }
        }
        ImGui.EndChild();
    }

    private void DrawLiveRows(List<LiveSighting> rows)
    {
        var width = MathF.Max(620f, ImGui.GetContentRegionAvail().X - 16f);
        var weights = new[] { 0.13f, 0.075f, 0.19f, 0.19f, 0.10f, 0.07f, 0.10f, 0.145f };
        var titles = new[] { "服务器", "等阶", "目标", "区域", "坐标", "HP", "最后上报", "结论" };
        var offsets = new float[weights.Length + 1];
        for (var i = 0; i < weights.Length; i++)
            offsets[i + 1] = offsets[i] + width * weights[i];

        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        const float headerHeight = 27f;
        const float rowHeight = 34f;
        const float rowGap = 2f;

        dl.AddRectFilled(origin, new Vector2(origin.X + width, origin.Y + headerHeight), Theme.U32(Theme.Panel, 0.95f), 5f);
        for (var i = 0; i < titles.Length; i++)
            dl.AddText(new Vector2(origin.X + offsets[i] + 8f, origin.Y + 6f), Theme.U32(Theme.Dim), titles[i]);

        var top = origin.Y + headerHeight + 4f;
        for (var i = 0; i < rows.Count; i++)
        {
            var s = rows[i];
            var min = new Vector2(origin.X, top + i * (rowHeight + rowGap));
            var max = min + new Vector2(width, rowHeight);
            ImGui.SetCursorScreenPos(min);
            ImGui.PushID("nhg_live_row_" + i + "_" + s.RawId + "_" + s.WorldId);
            var clicked = ImGui.InvisibleButton("##row", new Vector2(width, rowHeight));
            var hovered = ImGui.IsItemHovered();
            var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);

            var lowHp = s.Progress is > 0 and < 30;
            if (hovered)
                dl.AddRectFilled(min, max, Theme.U32(Theme.PanelHover, 0.95f), 5f);
            else if (lowHp)
                dl.AddRectFilled(min, max, Theme.U32(Theme.Hex("#5A252B"), 0.72f), 5f);
            else if (i % 2 == 0)
                dl.AddRectFilled(min, max, Theme.U32(Theme.Panel, 0.40f), 5f);
            if (hovered)
                dl.AddRect(min, max, Theme.U32(Theme.Gold, 0.35f), 5f, ImDrawFlags.None, 1f);

            var y = min.Y + (rowHeight - ImGui.GetTextLineHeight()) / 2f;
            var worldName = s.World?.Name ?? s.WorldName.Trim();
            var territory = string.IsNullOrWhiteSpace(s.TerritoryName)
                ? (this.controller.Mobs.TryGet(s.RawId, out var mob) ? mob.TerritoryName : string.Empty)
                : s.TerritoryName;
            var hunt = this.controller.FindHuntBySonarId(s.RawId);
            var reach = HuntController.IsSClassRank(s.Rank) ? this.controller.ReachSighting(s) : null;

            dl.AddText(new Vector2(min.X + offsets[0] + 8f, y), Theme.U32(Theme.Text), FitText(worldName, width * weights[0] - 16f));

            var rankLabel = RankText(s.Rank);
            var rankWidth = MathF.Max(24f, ImGui.CalcTextSize(rankLabel).X + 10f);
            var badgeMin = new Vector2(min.X + offsets[1] + 4f, min.Y + (rowHeight - 19f) / 2f);
            var badgeMax = badgeMin + new Vector2(rankWidth, 19f);
            dl.AddRectFilled(badgeMin, badgeMax, Theme.U32(RankColor(s.Rank)), 4f);
            var rankSize = ImGui.CalcTextSize(rankLabel);
            dl.AddText(new Vector2(badgeMin.X + (rankWidth - rankSize.X) / 2f, badgeMin.Y + (19f - rankSize.Y) / 2f - 1f),
                Theme.U32(Theme.PanelDeep), rankLabel);

            var target = string.IsNullOrWhiteSpace(s.Name)
                ? (this.controller.Mobs.TryGet(s.RawId, out var mobName) ? mobName.Name : "—")
                : s.Name;
            dl.AddText(new Vector2(min.X + offsets[2] + 8f, y), Theme.U32(Theme.Hex("#FFF4DF")), FitText(target, width * weights[2] - 16f));
            dl.AddText(new Vector2(min.X + offsets[3] + 8f, y), Theme.U32(Theme.Muted), FitText(string.IsNullOrWhiteSpace(territory) ? "—" : territory, width * weights[3] - 16f));
            dl.AddText(new Vector2(min.X + offsets[4] + 8f, y), Theme.U32(Theme.Muted), FormattableString.Invariant($"{s.X:0.0}, {s.Y:0.0}"));
            dl.AddText(new Vector2(min.X + offsets[5] + 8f, y), Theme.U32(lowHp ? Theme.Danger : Theme.Text), s.Progress + "%");
            dl.AddText(new Vector2(min.X + offsets[6] + 8f, y), Theme.U32(Theme.Muted), FmtReportAge(s.LastUpdated));
            dl.AddText(new Vector2(min.X + offsets[7] + 8f, y),
                Theme.U32(reach is null ? Theme.Muted : Theme.ReachColor(reach.Kind)),
                FitText(reach?.Label ?? "存活", width * weights[7] - 16f));

            if (clicked)
                this.LeftClickHunt(s.Rank, target, s.Progress, this.controller.TravelTarget(s));
            if (rightClicked && hunt is not null)
                this.OpenSDetail(hunt);

            if (hovered)
            {
                var tip = $"{RankText(s.Rank)} · {target}\n{worldName} · {(string.IsNullOrWhiteSpace(territory) ? "—" : territory)}\n" +
                          $"X:{s.X:0.0} Y:{s.Y:0.0} · HP {s.Progress}% · 最后上报 {FmtReportAge(s.LastUpdated)}\n";
                if (reach is not null)
                    tip += $"{reach.Label}：{reach.Reason}\n";
                tip += "左键：默语坐标链接 + 最近以太之晶传送 · " + (hunt is not null ? "右键：打开 S 级图鉴详情" : "右键：该等阶暂无独立详情");
                ImGui.SetTooltip(tip);
            }
            ImGui.PopID();
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, top + rows.Count * (rowHeight + rowGap)));
        ImGui.Dummy(new Vector2(1, 1));
    }

    public void ShowLiveView()
    {
        this.viewMode = "live";
        this.IsOpen = true;
    }

    public void OpenSDetail(HuntEntry hunt)
    {
        this.controller.SelectedId = hunt.Id;
        this.controller.Filter = "all";
        this.controller.Search = string.Empty;
        this.searchBuffer = string.Empty;
        this.viewMode = "codex";
        this.IsOpen = true;
    }

    private void EchoSighting(string rank, string name, int hpPercent, HuntTravelTarget target)
    {
        Plugin.EchoHunt(rank, name, hpPercent, target.TerritoryName, target.WorldName,
            target.TerritoryTypeId, target.MapId, target.X, target.Y);
        this.SetMessage("已输出默语：" + Plugin.FormatEchoHunt(rank, name, hpPercent, target.TerritoryName, target.WorldName));
    }

    private void LeftClickHunt(string rank, string name, int hpPercent, HuntTravelTarget target)
    {
        this.EchoSighting(rank, name, hpPercent, target);
        this.RequestTravel(target);
    }

    private void RequestTravel(HuntTravelTarget target)
    {
        Plugin.Travel.TravelTo(this.controller.CurrentWorld, target, out var message);
        this.SetMessage(message);
    }

    private static string RankText(string rank) => rank switch
    {
        "SSMinion" => "SS 小怪",
        "SS" => "SS",
        "S" => "S",
        "A" => "A",
        "B" => "B",
        _ => rank,
    };

    private static Vector4 RankColor(string rank) => rank switch
    {
        "S" => Theme.Gold,
        "A" => Theme.Mint,
        "B" => Theme.Sky,
        "SS" => Theme.Violet,
        "SSMinion" => Theme.Hex("#F2A8B8"),
        _ => Theme.Inactive,
    };

    private static string PatchText(int patch) => patch > 0 ? patch + ".0" : "—";

    private static string FmtReportAge(DateTimeOffset lastUpdated)
    {
        var seconds = Math.Max(0, (int)(DateTimeOffset.UtcNow - lastUpdated).TotalSeconds);
        if (seconds < 60) return $"-{seconds}s";
        if (seconds < 3600) return $"-{seconds / 60}m{seconds % 60:00}s";
        return $"-{seconds / 3600}h{seconds % 3600 / 60:00}m";
    }

    private void DrawTabsAndToolbar()
    {
        ImGui.SetNextItemWidth(235f);
        if (ImGui.InputTextWithHint("##nhg_search", "搜索怪物、地图、服务器…", ref this.searchBuffer, 80))
            this.controller.Search = this.searchBuffer;

        if (!string.IsNullOrEmpty(this.searchBuffer))
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("清除"))
            {
                this.searchBuffer = string.Empty;
                this.controller.Search = string.Empty;
            }
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(150f);
        if (ImGui.BeginCombo("##nhg_sort", "排序 · " + SortLabel(this.controller.Sort)))
        {
            foreach (var (value, label) in new[] { ("fresh", "最新确认"), ("found", "最新发现"), ("rankver", "等阶与版本"), ("zone", "地区与地图") })
            {
                if (ImGui.Selectable(label + "##nhg_sort_" + value, this.controller.Sort == value))
                    this.controller.SetSort(value);
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("图标");
        foreach (var (value, label) in new[] { ("s", "S"), ("m", "M"), ("l", "L") })
        {
            ImGui.SameLine();
            if (this.PillButton(label, this.controller.Density == value, "nhg_density_" + value, Theme.Gold))
                this.controller.SetDensity(value);
        }
    }

    private void DrawFilterChips(ViewSnapshot vm)
    {
        var defs = new[]
        {
            ("all", "全部", ""),
            ("ready", "可去", "● "),
            ("wait", "待确认", "● "),
            ("blocked", "去不了", "● "),
            ("inactive", "暂无情报", "● "),
        };
        foreach (var (value, label, dot) in defs)
        {
            var count = vm.Counts.TryGetValue(value, out var n) ? n : 0;
            if (this.PillButton($"{dot}{label} {count}", this.controller.Filter == value, "nhg_filter_" + value, Theme.Gold))
            {
                this.controller.Filter = value;
            }
            ImGui.SameLine();
        }
        ImGui.NewLine();
    }

    private void DrawUnsupportedTab()
    {
        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, "同一张图鉴 · 这一页还没装样本");
        ImGui.TextWrapped("本地 v0.1.17 的 S 级图鉴只装载了 47 只 S 级；SS / SS 小怪按 S 类显示。左键同时输出默语并请 Lifestream 经以太之晶传送。");
        if (ImGui.Button("回到 S 级"))
            this.controller.Tab = "S";
    }

    private void DrawMainArea(ViewSnapshot vm)
    {
        var available = ImGui.GetContentRegionAvail();
        var height = MathF.Max(220f, available.Y - 52f);
        var mainVisible = ImGui.BeginChild("##nhg_main_area", new Vector2(0, height), false, ImGuiWindowFlags.None);
        if (mainVisible)
        {
            var selected = this.GetSelectedHunt();
            if (selected is null)
            {
                this.DrawListArea(vm);
            }
            else
            {
                var listWidth = MathF.Max(300f, ImGui.GetContentRegionAvail().X - DrawerWidth - 8f);
                var listVisible = ImGui.BeginChild("##nhg_list", new Vector2(listWidth, 0f), false, ImGuiWindowFlags.None);
                if (listVisible)
                    this.DrawListArea(vm);
                ImGui.EndChild();

                ImGui.SameLine(0f, 8f);
                var detailVisible = ImGui.BeginChild("##nhg_detail", new Vector2(0f, 0f), true, ImGuiWindowFlags.None);
                if (detailVisible)
                    this.DrawDetail(selected);
                ImGui.EndChild();
            }
        }
        ImGui.EndChild();
    }

    private void DrawListArea(ViewSnapshot vm)
    {
        var filtered = this.controller.Filter == "all"
            ? vm.Searched
            : vm.Searched.Where(h => Theme.GroupKey(vm.Reach[h.Id].Group) == this.controller.Filter).ToList();

        if (vm.Base.Count == 0)
        {
            ImGui.TextColored(Theme.GoldSoft, "数据清单为空");
            ImGui.TextWrapped("请确认 Data\\hunts.json 与 Data\\worlds.json 位于 DLL 同目录后重载插件。");
            return;
        }

        if (vm.Searched.Count == 0)
        {
            this.DrawEmptyState($"找不到“{this.controller.Search.Trim()}”", "试试怪物名、地图、服务器，或只输入名字的一部分。", "清除搜索", () =>
            {
                this.searchBuffer = string.Empty;
                this.controller.Search = string.Empty;
            });
            return;
        }

        if (filtered.Count == 0)
        {
            if (this.controller.Filter == "ready")
                this.DrawEmptyState("现在没有可去的 S 级", "剩下的存活情报要么过期待确认，要么有已知阻挡。切到“全部”看看它们卡在哪里。", "查看全部", () => this.controller.Filter = "all");
            else if (this.controller.Filter == "wait")
                this.DrawEmptyState("现在没有待确认的 S 级", "每一只存活 S 级都有明确结论：现在可去，或已知去不了。", "查看全部", () => this.controller.Filter = "all");
            else if (this.controller.Filter == "blocked")
                this.DrawEmptyState("没有去不了的 S 级", "当前没有已知阻挡。", "查看全部", () => this.controller.Filter = "all");
            else if (this.controller.Filter == "inactive")
                this.DrawEmptyState("没有暂无情报的 S 级", "全量图鉴里的每一只 S 级都已经收到存活报告。", "查看全部", () => this.controller.Filter = "all");
            else
                this.DrawEmptyState($"“{this.controller.Search.Trim()}”不在当前分组", "搜索只在当前可去状态里查找。试试“全部”。", "查看全部", () => this.controller.Filter = "all");
            return;
        }

        foreach (var group in new[] { ReachGroup.Ready, ReachGroup.Wait, ReachGroup.Blocked, ReachGroup.Inactive })
        {
            var list = filtered.Where(h => vm.Reach[h.Id].Group == group).ToList();
            if (list.Count == 0)
                continue;

            var key = Theme.GroupKey(group);
            var canCollapse = this.controller.CanCollapse(group);
            var collapsed = canCollapse && this.controller.Collapsed.Contains(key);
            this.DrawGroupHeader(group, list, vm, collapsed, canCollapse, key);
            if (collapsed)
                continue;

            this.DrawTileGrid(this.controller.SortForDisplay(list), vm, group);
            ImGui.Spacing();
        }
    }

    private void DrawGroupHeader(ReachGroup group, List<HuntEntry> list, ViewSnapshot vm, bool collapsed, bool canCollapse, string key)
    {
        var color = Theme.GroupColor(group);
        ImGui.TextColored(color, $"● {Theme.GroupTitle(group)}  {list.Count}");
        ImGui.SameLine();
        ImGui.TextDisabled(this.GroupSubtitle(group, list, vm, collapsed));

        if (canCollapse)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton((collapsed ? "展开" : "收起") + "##nhg_group_toggle_" + key))
            {
                if (!this.controller.Collapsed.Add(key))
                    this.controller.Collapsed.Remove(key);
            }
        }
    }

    private string GroupSubtitle(ReachGroup group, List<HuntEntry> list, ViewSnapshot vm, bool collapsed)
    {
        if (group == ReachGroup.Ready)
        {
            var same = list.Count(h => vm.Reach[h.Id].Kind == ReachKind.Same);
            var dc = list.Count(h => vm.Reach[h.Id].Kind == ReachKind.Dc);
            var xdc = list.Count(h => vm.Reach[h.Id].Kind == ReachKind.Xdc);
            return $"同服 {same} · 跨服 {dc}" + (xdc > 0 ? $" · 跨区 {xdc}" : string.Empty) + " · 左键默语坐标+最近以太之晶 / 右键详情";
        }
        if (group == ReachGroup.Wait)
            return string.Join(" / ", list.Select(h => vm.Reach[h.Id].EtaText).Distinct());
        if (group == ReachGroup.Blocked)
            return collapsed ? "未计入可去" : "未计入可去 · 路线仅作参考";
        return collapsed ? "本轮还没有收到存活目击 · 展开查看" : "未收到存活报告 · 不计入可去 · 出现后立即重算";
    }

    private void DrawTileGrid(List<HuntEntry> list, ViewSnapshot vm, ReachGroup group)
    {
        if (list.Count == 0)
            return;

        var avail = ImGui.GetContentRegionAvail();
        var art = this.controller.Density == "s" ? 64f : this.controller.Density == "l" ? 122f : 88f;
        var tileMin = art + 62f;
        var perRow = Math.Clamp((int)((avail.X + TileGap) / (tileMin + TileGap)), 1, 9);
        var tileWidth = (avail.X - TileGap * (perRow - 1)) / perRow;
        var tileHeight = art + 92f;
        var rows = (list.Count + perRow - 1) / perRow;
        var origin = ImGui.GetCursorScreenPos();

        for (var i = 0; i < list.Count; i++)
        {
            var hunt = list[i];
            var col = i % perRow;
            var row = i / perRow;
            var pos = new Vector2(origin.X + col * (tileWidth + TileGap), origin.Y + row * (tileHeight + TileGap));
            ImGui.SetCursorScreenPos(pos);
            ImGui.PushID(hunt.Id);
            var clicked = ImGui.InvisibleButton("##tile", new Vector2(tileWidth, tileHeight));
            var hovered = ImGui.IsItemHovered();
            var rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            if (clicked && hunt.Active)
            {
                var latest = hunt.LiveSightings.OrderByDescending(s => s.LastUpdatedMs).FirstOrDefault() ?? hunt.PrimarySighting;
                if (latest is not null)
                    this.LeftClickHunt(hunt.Rank, hunt.Name, latest.Progress, this.controller.TravelTarget(latest));
            }
            else if (clicked)
                this.controller.SelectedId = hunt.Id;
            if (rightClicked)
                this.controller.SelectedId = hunt.Id;

            var reach = vm.Reach[hunt.Id];
            this.DrawTile(hunt, reach, pos, tileWidth, tileHeight, art, hovered);
            if (hovered)
                ImGui.SetTooltip($"{hunt.Name} · {hunt.Zone}\n{reach.Label} — {reach.Reason}\n左键：默语坐标链接 + 最近以太之晶传送（仅存活时） · 右键：打开详情");
            ImGui.PopID();
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + rows * (tileHeight + TileGap)));
        ImGui.Dummy(new Vector2(1, 1));
    }

    private void DrawTile(HuntEntry hunt, ReachResult reach, Vector2 min, float width, float height, float art, bool hovered)
    {
        var dl = ImGui.GetWindowDrawList();
        var max = min + new Vector2(width, height);
        var centerX = min.X + width / 2f;
        var color = Theme.ReachColor(reach.Kind);
        var selected = this.controller.SelectedId == hunt.Id;

        if (selected)
        {
            dl.AddRectFilled(min, max, Theme.U32(Theme.Gold, 0.13f), 12f);
            dl.AddRect(min, max, Theme.U32(Theme.Gold, 0.55f), 12f, ImDrawFlags.None, 1.5f);
        }
        else if (hovered)
        {
            dl.AddRectFilled(min, max, Theme.U32(new Vector4(1, 1, 1, 0.045f)), 12f);
            dl.AddRect(min, max, Theme.U32(new Vector4(1, 1, 1, 0.07f)), 12f, ImDrawFlags.None, 1f);
        }

        var artMin = new Vector2(centerX - art / 2f, min.Y + 8f);
        var artMax = artMin + new Vector2(art, art);
        if (this.icons.TryGetHandle(hunt.Art, out var handle))
            dl.AddImage(handle, artMin, artMax);
        else
            dl.AddRectFilled(artMin, artMax, Theme.U32(color, 0.25f), art * 0.2f);

        if (reach.Group == ReachGroup.Inactive)
            dl.AddRectFilled(artMin, artMax, Theme.U32(Theme.PanelDeep, 0.26f), art * 0.2f);

        dl.AddRect(artMin, artMax, Theme.U32(color, 0.72f), art * 0.2f, ImDrawFlags.None, 1.5f);

        // S rank ribbon
        var badgeMin = artMin + new Vector2(5f, 5f);
        var badgeMax = badgeMin + new Vector2(18f, 20f);
        dl.AddRectFilled(badgeMin, badgeMax, Theme.U32(Theme.Gold, 0.96f), 4f);
        var sSize = ImGui.CalcTextSize("S");
        dl.AddText(new Vector2(badgeMin.X + (18f - sSize.X) / 2f, badgeMin.Y + (20f - sSize.Y) / 2f - 1f), Theme.U32(Theme.PanelDeep), "S");

        if (hunt.Pinned)
        {
            var pinCenter = new Vector2(artMax.X - 12f, artMin.Y + 15f);
            dl.AddCircleFilled(pinCenter, 7f, Theme.U32(Theme.PanelDeep, 0.75f));
            dl.AddText(pinCenter + new Vector2(-4.5f, -8f), Theme.U32(Theme.Gold), "★");
        }
        else if (hunt.IsNew)
        {
            var tagMin = new Vector2(artMax.X - 34f, artMin.Y + 5f);
            dl.AddRectFilled(tagMin, tagMin + new Vector2(29f, 15f), Theme.U32(Theme.Gold), 3f);
            dl.AddText(tagMin + new Vector2(4f, 1f), Theme.U32(Theme.PanelDeep), "NEW");
        }

        // State row: dot + label + eta
        var stateY = artMax.Y + 7f;
        var labelSize = ImGui.CalcTextSize(reach.Label);
        var etaSize = ImGui.CalcTextSize(reach.EtaText);
        var totalWidth = 6f + 5f + labelSize.X + 6f + etaSize.X;
        var x = centerX - totalWidth / 2f;
        var dotCenter = new Vector2(x + 3f, stateY + labelSize.Y / 2f);
        dl.AddCircleFilled(dotCenter, 2.7f, Theme.U32(color));
        x += 11f;
        dl.AddText(new Vector2(x, stateY), Theme.U32(color), reach.Label);
        x += labelSize.X + 6f;
        dl.AddText(new Vector2(x, stateY), Theme.U32(Theme.Muted), reach.EtaText);

        var nameY = stateY + 20f;
        var name = FitText(hunt.Name, width - 10f);
        var nameSize = ImGui.CalcTextSize(name);
        dl.AddText(new Vector2(centerX - nameSize.X / 2f, nameY), Theme.U32(reach.Group == ReachGroup.Inactive ? Theme.Hex("#C9D3DD") : Theme.Hex("#F5F1E8")), name);

        var placeY = nameY + 21f;
        var place = reach.Group == ReachGroup.Inactive
            ? $"{hunt.Zone} · {(HuntController.ExpansionNames.TryGetValue(hunt.Exp, out var expName) ? expName : hunt.Exp)}"
            : $"{hunt.Zone} · {hunt.World}";
        var placeText = FitText(place, width - 8f);
        var placeSize = ImGui.CalcTextSize(placeText);
        dl.AddText(new Vector2(centerX - placeSize.X / 2f, placeY), Theme.U32(Theme.Muted), placeText);

        var metaY = placeY + 18f;
        if (reach.Group == ReachGroup.Inactive)
        {
            const string emptyMeta = "未收到存活报告";
            var mSize = ImGui.CalcTextSize(emptyMeta);
            dl.AddText(new Vector2(centerX - mSize.X / 2f, metaY), Theme.U32(Theme.Dim), emptyMeta);
        }
        else
        {
            var pulled = hunt.Hp < 100;
            var meta = $"{HuntController.FmtAge(this.controller.AgeOf(hunt))} · " + (pulled ? $"已开怪 {hunt.Hp}% HP" : "100% HP");
            var mSize = ImGui.CalcTextSize(meta);
            dl.AddText(new Vector2(centerX - mSize.X / 2f, metaY), Theme.U32(pulled ? Theme.Amber : Theme.Dim), meta);
        }
    }

    private void DrawDetail(HuntEntry hunt)
    {
        var reach = this.controller.Reach(hunt);
        var age = this.controller.AgeOf(hunt);
        var expName = HuntController.ExpansionNames.TryGetValue(hunt.Exp, out var e) ? e : hunt.Exp;
        var color = Theme.ReachColor(reach.Kind);

        ImGui.TextColored(Theme.Gold, $"{hunt.Rank} 级恶名精英 · {expName}");
        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 20f, ImGui.GetWindowWidth() - 56f));
        if (ImGui.SmallButton("关闭##nhg_close_detail"))
        {
            this.controller.SelectedId = null;
            return;
        }

        ImGui.Spacing();
        if (this.icons.TryGetHandle(hunt.Art, out var detailHandle))
            ImGui.Image(detailHandle, new Vector2(84f, 84f));
        else
            ImGui.Dummy(new Vector2(84f, 84f));

        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Cream, hunt.Name);
        ImGui.TextDisabled(hunt.En + " · S-RANK MARK");
        ImGui.TextColored(Theme.Muted, $"{hunt.Zone} · {hunt.World} · {hunt.Dc}");
        ImGui.EndGroup();

        ImGui.Spacing();
        ImGui.TextColored(color, $"● {reach.Label}");
        ImGui.SameLine();
        var etaText = reach.Kind == ReachKind.Inactive
            ? "等待目击"
            : reach.Group == ReachGroup.Ready
                ? $"末次确认 {HuntController.FmtAgo(age)}"
                : reach.EtaText;
        ImGui.TextColored(Theme.Muted, etaText);
        ImGui.TextWrapped(reach.Reason);
        var threshold = reach.Kind switch
        {
            ReachKind.Same => "90 秒",
            ReachKind.Dc => "75 秒",
            ReachKind.Xdc => "60 秒",
            _ => "—",
        };
        if (reach.Group != ReachGroup.Inactive)
        {
            var instance = hunt.PrimarySighting?.InstanceLabel ?? string.Empty;
            ImGui.TextDisabled($"{HuntController.FmtAge(age)}{instance} · 阈值 {threshold}");
        }

        ImGui.Separator();

        if (reach.Group == ReachGroup.Inactive)
        {
            this.DrawInactiveDetail(hunt, reach);
            return;
        }

        var primary = reach.Group switch
        {
            ReachGroup.Ready => reach.Kind switch
            {
                ReachKind.Same => "前往并传送（演示）",
                ReachKind.Dc => "跨服前往（演示）",
                _ => "跨区前往（演示）",
            },
            ReachGroup.Wait => "立即刷新平台数据",
            _ => "开启跨区远行",
        };

        if (ImGui.Button(primary + "##nhg_primary", new Vector2(-1f, 32f)))
        {
            if (reach.Group == ReachGroup.Ready)
            {
                var (steps, _, _) = this.controller.BuildRoute(hunt, reach);
                this.SetMessage($"已发出“出发”请求（演示）：{string.Join(" → ", steps.Select(s => s.Title))}");
            }
            else if (reach.Group == ReachGroup.Wait)
            {
                this.live.RequestRefresh();
                this.SetMessage("已请求刷新实时快照；不会用模拟确认把过期情报变成可去。");
            }
            else
            {
                this.controller.ToggleCrossDc(true);
                this.SetMessage("已开启跨大区远行，跨区 S 级按跨区路线重算。");
            }
        }

        if (ImGui.SmallButton("地图标点（演示）"))
            this.SetMessage($"已在地图标点（演示）：{hunt.Name} · {hunt.Zone} · X:{hunt.X:0.0} Y:{hunt.Y:0.0}");
        ImGui.SameLine();
        var latestForAction = hunt.LiveSightings.OrderByDescending(s => s.LastUpdatedMs).FirstOrDefault() ?? hunt.PrimarySighting;
        var latestTarget = latestForAction is null ? (HuntTravelTarget?)null : this.controller.TravelTarget(latestForAction);
        if (ImGui.SmallButton("默语输出"))
        {
            if (latestTarget is { } echoTarget)
                this.EchoSighting(hunt.Rank, hunt.Name, latestForAction!.Progress, echoTarget);
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Lifestream 前往"))
        {
            if (latestTarget is { } travelTarget)
                this.RequestTravel(travelTarget);
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(hunt.Pinned ? "取消置顶" : "置顶"))
        {
            hunt.Pinned = !hunt.Pinned;
            this.SetMessage(hunt.Pinned ? $"已置顶 {hunt.Name}" : $"已取消置顶 {hunt.Name}");
        }

        ImGui.Separator();
        ImGui.TextColored(Theme.GoldSoft, "情报");
        var pulled = hunt.Hp < 100;
        ImGui.BulletText("状态：" + (pulled ? $"已开怪 · {hunt.Hp}% HP" : "健康 · 100% HP"));
        ImGui.BulletText("在场玩家：平台未提供");
        ImGui.BulletText($"首次发现：{HuntController.FmtAgo(hunt.FoundAgo)}");
        ImGui.BulletText($"本次存活点位：{hunt.LiveSightings.Count} 处");
        if (hunt.LiveSightings.Count > 1)
        {
            foreach (var sighting in hunt.LiveSightings)
            {
                var mark = ReferenceEquals(sighting, hunt.PrimarySighting) ? "  ← 当前采用" : string.Empty;
                var sightingAge = Math.Max(0, (DateTimeOffset.UtcNow - sighting.LastUpdated).TotalSeconds);
                ImGui.BulletText($"{sighting.World?.Name ?? sighting.WorldName} · {HuntController.FmtAgo(sightingAge)} · {sighting.Progress}% HP · X:{sighting.X:0.0} Y:{sighting.Y:0.0}{sighting.InstanceLabel}{mark}");
            }
        }

        ImGui.Separator();
        ImGui.TextColored(Theme.GoldSoft, "路线");
        var (routeSteps, _, footNote) = this.controller.BuildRoute(hunt, reach);
        for (var i = 0; i < routeSteps.Count; i++)
        {
            var step = routeSteps[i];
            ImGui.TextColored(Theme.Cream, $"{i + 1}. {step.Title}");
            ImGui.TextWrapped("   " + step.Sub);
            if (step.Seconds is double sec)
                ImGui.TextDisabled($"   约 {HuntController.FmtDuration(sec)}");
        }
        ImGui.TextWrapped(string.IsNullOrEmpty(footNote) ? "到达后请按队伍标点集合。" : footNote);

        ImGui.Separator();
        ImGui.TextColored(Theme.GoldSoft, "位置");
        this.DrawMiniMap(hunt);
        if (ImGui.SmallButton("复制坐标"))
        {
            ImGui.SetClipboardText($"X:{hunt.X:0.0} Y:{hunt.Y:0.0} · {hunt.Zone}");
            this.SetMessage($"已复制坐标：X:{hunt.X:0.0} Y:{hunt.Y:0.0} · {hunt.Zone}");
        }
        ImGui.Spacing();
        ImGui.TextWrapped("可去只说明按最后已知信息，路线可用、情报够新；不是游戏官方承诺。平台不提供 ETA / 排队时间，本插件不估算这些数字。左键通过 Lifestream 的公共 IPC 请求传送，Lifestream 只送到区域以太之晶；不会后台换服或抢开。地图标点仍为演示。");
    }

    private void DrawInactiveDetail(HuntEntry hunt, ReachResult reach)
    {
        if (ImGui.Button("立即刷新平台数据##nhg_refresh_inactive", new Vector2(-1f, 32f)))
        {
            this.live.RequestRefresh();
            this.SetMessage("已请求刷新实时快照；若刚好有新的目击，下一轮会把它带回可去判定。");
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.GoldSoft, "图鉴资料");
        var expName = HuntController.ExpansionNames.TryGetValue(hunt.Exp, out var e) ? e : hunt.Exp;
        ImGui.BulletText($"资料片：{expName}");
        ImGui.BulletText($"地图：{hunt.Zone}");
        ImGui.BulletText("当前状态：暂无情报");
        ImGui.BulletText("收到存活目击后：立刻按当前世界与新鲜度重算");
        ImGui.Spacing();
        ImGui.TextWrapped("我不是猎神始终保留常规 S 级全量 47 只的图鉴位置。没有存活目击的 S 级显示为“暂无情报”，不占用“现在可去”的计数，也不会估算 ETA、编造路线。");
        ImGui.TextWrapped("本轮实时快照没有这只 S 级的存活目击。插件不会模拟收到上报，也不会替你改状态；点“立即刷新平台数据”只会请求重新读取实时快照。");
    }

    private void DrawMiniMap(HuntEntry hunt)
    {
        var width = MathF.Max(120f, ImGui.GetContentRegionAvail().X);
        var size = new Vector2(width, 112f);
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var end = pos + size;
        dl.AddRectFilled(pos, end, Theme.U32(Theme.PanelDeep, 0.9f), 8f);
        dl.AddRect(pos, end, Theme.U32(Theme.Line), 8f, ImDrawFlags.None, 1f);

        for (var i = 1; i < 4; i++)
        {
            var xx = pos.X + width * i / 4f;
            dl.AddLine(new Vector2(xx, pos.Y + 8f), new Vector2(xx, end.Y - 8f), Theme.U32(Theme.WithAlpha(Theme.Line, 0.55f)), 1f);
            var yy = pos.Y + size.Y * i / 4f;
            dl.AddLine(new Vector2(pos.X + 8f, yy), new Vector2(end.X - 8f, yy), Theme.U32(Theme.WithAlpha(Theme.Line, 0.55f)), 1f);
        }
        dl.AddCircle(new Vector2(pos.X + width * 0.56f, pos.Y + 55f), 34f, Theme.U32(Theme.WithAlpha(Theme.Line, 0.7f)), 0, 1.2f);
        dl.AddCircle(new Vector2(pos.X + width * 0.56f, pos.Y + 55f), 17f, Theme.U32(Theme.WithAlpha(Theme.Line, 0.55f)), 0, 1.2f);

        var nx = Math.Clamp((hunt.X - 8f) / 32f, 0f, 1f);
        var ny = Math.Clamp((hunt.Y - 4f) / 34f, 0f, 1f);
        var marker = new Vector2(pos.X + width * (0.24f + nx * 0.44f), pos.Y + 24f + ny * 58f);
        dl.AddCircleFilled(marker, 5f, Theme.U32(Theme.Gold));
        dl.AddLine(marker + new Vector2(-11f, 0), marker + new Vector2(11f, 0), Theme.U32(Theme.WithAlpha(Theme.Gold, 0.55f)), 1.3f);
        dl.AddLine(marker + new Vector2(0, -11f), marker + new Vector2(0, 11f), Theme.U32(Theme.WithAlpha(Theme.Gold, 0.55f)), 1.3f);
        dl.AddText(pos + new Vector2(10f, size.Y - 18f), Theme.U32(Theme.Muted), $"X:{hunt.X:0.0} · Y:{hunt.Y:0.0}");
        dl.AddText(new Vector2(end.X - 60f, pos.Y + 7f), Theme.U32(Theme.Dim), "点位示意");

        ImGui.Dummy(size);
    }

    private void DrawFooter()
    {
        ImGui.Separator();
        if (DateTimeOffset.Now < this.messageUntil)
        {
            ImGui.TextColored(Theme.Gold, this.message);
        }
        else
        {
            var status = this.live.GetStatus();
            var stateColor = status.State == LiveFeedState.Error ? Theme.Amber : status.State == LiveFeedState.Online ? Theme.Mint : Theme.Muted;
            var success = status.LastSuccess is DateTimeOffset last
                ? $" · 最近成功 {last.ToLocalTime():HH:mm:ss}"
                : string.Empty;
            ImGui.TextColored(stateColor, $"● {status.Message}{success}");
            ImGui.TextDisabled($"实时快照 · {this.controller.CurrentWorld} · {this.controller.CurrentDc} · 5 秒轮询 · 左键默语坐标+最近以太之晶 / 右键详情");
        }
    }

    private void DrawEmptyState(string title, string description, string actionLabel, Action action)
    {
        ImGui.Spacing();
        ImGui.Dummy(new Vector2(0, 36));
        ImGui.TextColored(Theme.GoldSoft, title);
        ImGui.TextWrapped(description);
        if (ImGui.Button(actionLabel, new Vector2(150f, 0f)))
            action();
    }

    private HuntEntry? GetSelectedHunt()
    {
        if (string.IsNullOrEmpty(this.controller.SelectedId))
            return null;
        var hunt = this.controller.Hunts.FirstOrDefault(h => h.Id == this.controller.SelectedId && !h.Removed);
        if (hunt is null)
            this.controller.SelectedId = null;
        return hunt;
    }

    private bool PillButton(string label, bool active, string id, Vector4 tint)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, active ? tint : Theme.PanelHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, active ? Theme.GoldSoft : Theme.Panel);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.Gold);
        ImGui.PushStyleColor(ImGuiCol.Text, active ? Theme.PanelDeep : Theme.Text);
        var clicked = ImGui.SmallButton(label + "##" + id);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    private void SetMessage(string text)
    {
        this.message = text;
        this.messageUntil = DateTimeOffset.Now.AddSeconds(4.5);
    }

    private static string SortLabel(string sort) => sort switch
    {
        "fresh" => "最新确认",
        "found" => "最新发现",
        "rankver" => "等阶与版本",
        "zone" => "地区与地图",
        _ => "最新确认",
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
