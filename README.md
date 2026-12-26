# 我不是猎神 · NotHuntGod

> 一款便捷的狩猎插件，让你舒适的享用s怪，降低狩猎阙值

面向 **FFXIV 国服（卫月 / XIVLauncherCN + Dalamud API 15）** 的狩猎插件。v0.4.06 的实时数据来自 **OmniToolbox 狩猎播报的本地 IPC**（`OmniToolbox.Hunt.GetSnapshot`、`OmniToolbox.Hunt.Updated` / `Event`），不再轮询 Garland Nest HTTP API。

**当前版本：v0.4.06** ｜ **Dalamud API 15** ｜ **.NET 10**

![我不是猎神 HTML 交互原型主界面（演示数据，不是 DLL 的实机截图）](预览.png)

> 上图是浏览器交互原型（`mockup/`，演示数据）的界面预览，不是插件在游戏里的实时截图。

## 功能

- **实时狩猎列表（OmniToolbox 本地 IPC）**：通过 OmniToolbox 的狩猎播报读取 A / B / S / SS / SS 小怪的存活目击，并订阅 `Updated` / `Event` 事件；每 10 秒补读一次本地 IPC 快照作为兜底。支持等阶 / 版本多选和关键词搜索。
- **S怪图鉴**：47 只常规 S 级怪物图鉴，带怪物外形图、搜索、状态筛选和排序；SS / SS 小怪 6 只的资料与最近记录在顶栏的独立窗口打开。
- **存活状态**：界面状态统一显示为「存活」，并保留同服 / 跨服 / 信息较旧等提示。首次目击起超过 30 分钟仍未收到击杀信息的存活目击会自动从实时列表清除；信息过旧判定已延长到 5 分钟。
- **传送 + 默语坐标链接**：左键点击存活目击，通过 Lifestream 的公共 IPC 请求传送到目标服务器 / 区域以太之晶（含跨服）；安装 Divination.AetheryteLinkInChat 时优先用它的“最近以太之晶”逻辑。右键点击输出带原生地图链接（MapLinkPayload）的 `S 名称 HP N% 区域服务器` 到默语（Echo）；**Shift+右键**打开 S 级详情。需要自行安装并启用 Lifestream，传送不会自动跑到坐标点。
- **寻路到附近（Navex 联动）**：在设置「出发条件」里开启「寻路到附近（Navex 联动）」（默认关闭）。跨服 / 传送完成后（会等待加载画面结束），自动请 Navex 按目标位置匹配 S / SS 刷新点库（47 张野外地图、806 个 S 点、18 个 SS 点）；有对应刷新点的固定等待点位 B 就前往 B，否则前往距目标 40 米以上的附近安全点位 A。A 优先选无人点，候选点有人也先过去，到达后再沿 XYZ 做小幅微调（不与其他玩家重叠、不减小与 S 怪的距离）。A 点的落地查询以 S 怪自身高度为基准（失败时才回退到玩家高度），修复了大额高度差地图上路径无法设置的问题。SS 小怪 / A / B 级只用 A；可勾选「无视所有固定点位，只执行 A 附近安全点位」。需安装并启用 Navex。
- **固定等待点位（Navex）**：设置「出发条件」可按当前位置的最近 S / SS 刷新点一键录入或清除固定等待点位；主界面和精简小窗顶栏也有「设为固定点位」按钮（附近有存活 S / SS 时生效）。
- **成就监控**：列出游戏「怪物狩猎」分类的 67 个成就及进度，可收藏；击杀后会自动刷新对应成就进度。
- **一键招募**：主界面顶部和精简模式小窗都有「一键招募」按钮；在设置里配置留言、本服招募和“一席限青魔且平均装备品级 531 以上”等条件后，可自动填写并提交游戏原生怪物狩猎招募。
- **一键退队**：主界面和精简窗的「一键招募」旁显示「一键退队」按钮（默认显示，可在设置「一键招募」页关闭）。退队不会解散队伍；若你正以队长身份招募队员，会先结束自己的招募再退出。
- **前置插件检测**：设置「关于」页会列出 Omni Toolbox、Lifestream、Divination.AetheryteLinkInChat 与 Navex 的安装 / 启用状态和版本，每秒自动刷新。
- **精简模式小窗**：`/nhg mini` 打开 420×360 小窗，只保留存活摘要与存活列表（含剩余 HP），继承主界面的筛选。
- **出现提示**：可按等阶 / 版本筛选；只在怪物第一次出现在新快照时弹出 Windows 通知栏，并可在「Windows 通知」设置页开关通知声音。
- **状态保存**：等阶 / 版本勾选、实时列表搜索、S怪图鉴筛选与搜索、主界面当前视图都会保存到配置。

> 实时列表 / 精简小窗的左键 = 默语输出并请求传送；S 级行和 S 级图鉴卡片右键打开详情。处于副本中时不会触发传送。

## 安装

### 方式一：添加到卫月自定义插件仓库（推荐）

在卫月的插件仓库 / 自定义插件仓库设置中添加下面的地址，保存并刷新后，在插件安装器里搜索「我不是猎神」并安装：

```text
https://raw.githubusercontent.com/smallh-123/NotHuntGod/main/pluginmaster.json
```

索引文件为 [`pluginmaster.json`](pluginmaster.json)；其中的安装 / 更新链接指向本仓库的 [v0.4.06 Release](https://github.com/smallh-123/NotHuntGod/releases/tag/v0.4.06)。

### 方式二：下载 Release 压缩包（手动安装）

1. 打开 [Releases](https://github.com/smallh-123/NotHuntGod/releases/latest)，下载最新的 `NotHuntGod-0.4.06.zip`。
2. 解压到一个固定目录（例如 `D:\Dalamud\NotHuntGod\`），确认 `NotHuntGod.dll` 就在这个目录里。
3. 游戏内打开 `/xlplugins` → 设置（Settings）→ **开发插件位置 / Dev Plugin Locations**，添加解压目录里的 `NotHuntGod.dll` 完整路径并启用。
4. 按提示重启游戏或卫月启动器。进入游戏后主窗口首次加载会自动打开；可用 `/nhg` 再次开关。

### 方式三：直接使用仓库里的 `dist`

仓库的 [`dist/`](dist/) 目录就是完整的可部署目录，里面的 `NotHuntGod.dll` 与方式二的 DLL 相同。把整个 `dist` 文件夹复制到固定位置，再按方式二的第 3、4 步把其中的 `NotHuntGod.dll` 加入开发插件位置即可。

**不要只复制 `NotHuntGod.dll` 单个文件**：同目录的 `NotHuntGod.json`、`NotHuntGod.deps.json`、`Assets/marks/*.webp`、`Data/*.json`（含新增的 `s_spawn_points.json` / `ss_spawn_points.json`）和 `images/icon.png` 都必须保留。v0.4.00 起已移除银山雀上报及其运行库，不再需要 `MQTTnet.dll` / `SilverDasher.Weaver.dll`。

### 依赖

- 国服卫月（XIVLauncherCN）+ Dalamud API 15（开发时使用 Dalamud 15.x / .NET 10）。
- **Omni Toolbox（必需）**：实时狩猎播报的数据源，通过其本地 IPC 读取；未安装 / 未启用时实时列表会等待 OmniToolbox IPC。请自行安装并启用。
- **Lifestream**：左键传送联动需要。
- **Divination.AetheryteLinkInChat**（可选）：按最新坐标选择最近以太之晶。
- **Navex**（可选）：开启「寻路到附近（Navex 联动）」后，到达目标服务器 / 区域时按刷新点库固定点位 B 或附近安全点位 A 自动寻路，再做 XYZ 小偏移微调。

设置「关于」页可以查看这些前置插件的安装 / 启用状态与版本。

## 命令

| 命令 | 作用 |
| --- | --- |
| `/nhg` | 开关主窗口 |
| `/nhg mini` | 打开精简模式小窗 |
| `/nhg refresh` | 立即刷新实时数据 |
| `/nhg settings` | 打开设置窗口 |
| `/nhg help` | 查看命令帮助 |

## 数据来源与隐私

- v0.4.06 的实时狩猎数据来自本机 **OmniToolbox 狩猎播报的本地 IPC**：`OmniToolbox.Hunt.GetSnapshot` 读取共享快照，`OmniToolbox.Hunt.Updated` / `OmniToolbox.Hunt.Event` 接收实时事件；每 10 秒补读一次本地快照作为兜底。
- **本插件不再请求 `nest.garlandtools.cn` 等 HTTP API**，也**已删除银山雀上报功能及相关依赖**；读取数据不需要账号或 Cookie，插件本身不上传数据。
- 数据来源与共享由 OmniToolbox 负责；请自行安装、启用并遵守其使用说明。
- 平台只提供位置、HP 百分比与时间戳；不提供排队时间、ETA、剩余击杀时间或在场人数，插件不会编造这些数字。
- 数据与接口由第三方提供，可能随时变化或不可用。

## 从源码构建

环境要求：Windows x64、.NET SDK 10.0、国服卫月安装（需要 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev\` 下的 Dalamud 引用程序集）。

```powershell
dotnet build plugin/NotHuntGod/NotHuntGod.csproj -c Release
```

构建输出的 `NotHuntGod.dll` 与 `NotHuntGod.json` 位于 `plugin/NotHuntGod/bin/Release/`。

离线数据集 / 规则预检：

```powershell
dotnet run --project plugin/tests/Preflight -c Release
```

游戏外加载冒烟测试（按 Dalamud 的字节加载方式加载 DLL 并注入 stub 服务）：

```powershell
dotnet run --project plugin/tests/LoadHarness -c Release -- plugin/NotHuntGod/bin/Release/NotHuntGod.dll "$env:APPDATA\XIVLauncherCN\addon\Hooks\dev"
```

载入测试只用于验证构造 / Dispose / IPC 调用形态，不能替代真实游戏内验证；当前版本尚未完成真实角色下的全流程实机验收（尤其是 OmniToolbox IPC、Navex 联动与传送）。

## 仓库结构

| 路径 | 内容 |
| --- | --- |
| [`pluginmaster.json`](pluginmaster.json) | 卫月 / Dalamud 自定义插件仓库索引 |
| [`plugin/NotHuntGod/`](plugin/NotHuntGod/) | Dalamud 插件源码（C#） |
| [`plugin/tests/`](plugin/tests/) | Preflight 纯 Core 预检、LoadHarness 游戏外加载测试 |
| [`dist/`](dist/) | 可直接导入卫月的 v0.4.06 构建产物与[安装说明](dist/安装说明.txt) |
| [`mockup/`](mockup/) | 单文件 HTML 交互原型（演示数据，可直接用浏览器打开） |
| [`icon/`](icon/) | 原创看板娘「小猎」图标的 PNG / SVG 源文件 |
| [`设计方案_v0.1.md`](设计方案_v0.1.md) | 早期设计稿与路线图（历史文档） |
| [`开发记录.md`](开发记录.md) | 原始开发过程记录（历史文档，可能有过时描述） |
| [`docs/更新记录.txt`](docs/更新记录.txt) | 旧版详细更新记录（历史文档） |

## 已知限制

- 游戏外编译、预检与加载 Harness 已通过；真实游戏角色中的 OmniToolbox IPC、Navex 固定点位 / 自动寻路、Lifestream 传送、一键退队与地图链接仍需以实机为准。
- 尚未实现：自建中继、小队 / 喊话等公共频道发言、地图标点、手动拖拽排序、A / B 独立详情、多语言等。
- 怪物外形图来自 FFXIV Console Games Wiki，版权归 Square Enix 及原上传者所有，详见 [`开发记录.md`](开发记录.md) 的来源表与说明；公开发行前请确认素材使用许可，必要时替换为自截或已授权素材。

## 许可证

本项目暂未附开源许可证，默认保留所有权利。第三方游戏素材与数据源的权利归各自权利人所有；本插件与 Square Enix / FFXIV 官方无关。
