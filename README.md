# 我不是猎神 · NotHuntGod

> 逆转时间，重启狩猎

> [!IMPORTANT]
> **本插件已停止通过卫月自定义仓库分发（2026-12-25）。** `pluginmaster.json` 已清空，卫月库链不再提供安装或更新；已安装的副本不会被自动卸载。仓库源码与历史 Release 仍保留。

面向 **FFXIV 国服（卫月 / XIVLauncherCN + Dalamud API 15）** 的狩猎插件。它默认读取 [Garland Nest（银山雀儿）](https://nest.garlandtools.cn) 的公开实时快照，在游戏里显示 A / B / S / SS / SS 小怪的存活目击、S 级图鉴与“可去”辅助判断，并可通过 Lifestream 发起传送请求；另带一个**默认关闭**的「银山雀上报」功能。

**当前版本：v0.2.01** ｜ **Dalamud API 15** ｜ **.NET 10**

![我不是猎神 HTML 交互原型主界面（演示数据，不是 DLL 的实机截图）](预览.png)

> 上图是浏览器交互原型（`mockup/`，演示数据）的界面预览，不是插件在游戏里的实时截图。

## 功能

- **实时狩猎列表**：每 5 秒读取 Garland Nest 公开快照，显示服务器、等阶、目标、区域、坐标、HP、最后上报时间与结论；支持等阶 / 版本多选和关键词搜索。
- **S怪图鉴**：47 只常规 S 级怪物图鉴，带真实怪物外形图、搜索、状态筛选和排序；SS / SS 小怪 6 只的资料与最近记录在顶栏的独立窗口打开。
- **可去判定**：根据当前角色所在世界 / 大区与目击新鲜度，辅助判断“可去 / 待确认 / 去不了 / 暂无情报”。这只是插件自己的辅助判断，并非游戏官方字段。
- **默语坐标链接 + 传送**：左键点击存活目击会向默语（Echo）输出带原生地图链接（MapLinkPayload）的 `S 名称 HP N% 区域服务器`，并通过 Lifestream 的公共 IPC 发起前往目标服务器 / 区域以太之晶的请求；安装 Divination.AetheryteLinkInChat 时优先用它的“最近以太之晶”逻辑。需要自行安装并启用 Lifestream，传送不会自动跑到坐标点。
- **成就监控**：列出游戏「怪物狩猎」分类的 67 个成就及进度，可收藏；击杀后会自动刷新对应成就进度。
- **一键招募**：主界面顶部和精简模式小窗都有「一键招募」按钮；在设置里配置留言、本服招募和“一席限青魔且平均装备品级 531 以上”等条件后，可自动填写并提交游戏原生怪物狩猎招募。
- **前置插件检测**：设置「关于」页会列出 Lifestream 与 AetheryteLinkInChat 的安装 / 启用状态和版本，每秒自动刷新；它们不是运行插件所必需的。
- **精简模式小窗**：`/nhg mini` 打开 420×360 小窗，只保留可去 / 待确认摘要与存活列表（含剩余 HP），继承主界面的筛选。
- **出现提示**：可按等阶 / 版本筛选；只在怪物第一次出现在新快照时弹出 Windows 通知栏，并可在「Windows 通知」设置页开关通知声音。
- **银山雀上报（默认关闭）**：设置「银山雀上报」页可手动启用；启用后会连接 `nest.garlandtools.cn` / `tree.garlandtools.cn`，按银山雀协议上传角色名、所属世界、当前服务器与位置、附近狩猎怪血量 / 出现与死亡、触发怪击杀记录及客户端校验信息。关闭时不会连接上传服务器，也不会上报任何数据。详见[数据来源与隐私](#数据来源与隐私)。
- **状态保存**：等阶 / 版本勾选、实时列表搜索、S怪图鉴筛选与搜索、主界面当前视图都会保存到配置。

> 实时列表 / 精简小窗的左键 = 默语输出并请求传送；S 级行和 S 级图鉴卡片右键打开详情。处于副本中时不会触发传送。

## 安装

### 方式一：添加到卫月自定义插件仓库（推荐）

在卫月的插件仓库 / 自定义插件仓库设置中添加下面的地址，保存并刷新后，在插件安装器里搜索「我不是猎神」并安装：

```text
https://raw.githubusercontent.com/smallh-123/NotHuntGod/main/pluginmaster.json
```

索引文件为 [`pluginmaster.json`](pluginmaster.json)；其中的安装 / 更新链接指向本仓库的 [v0.2.01 Release](https://github.com/smallh-123/NotHuntGod/releases/tag/v0.2.01)。

### 方式二：下载 Release 压缩包（手动安装）

1. 打开 [Releases](https://github.com/smallh-123/NotHuntGod/releases/latest)，下载最新的 `NotHuntGod-0.2.01.zip`。
2. 解压到一个固定目录（例如 `D:\Dalamud\NotHuntGod\`），确认 `NotHuntGod.dll` 就在这个目录里。
3. 游戏内打开 `/xlplugins` → 设置（Settings）→ **开发插件位置 / Dev Plugin Locations**，添加解压目录里的 `NotHuntGod.dll` 完整路径并启用。
4. 按提示重启游戏或卫月启动器。进入游戏后主窗口首次加载会自动打开；可用 `/nhg` 再次开关。

### 方式三：直接使用仓库里的 `dist`

仓库的 [`dist/`](dist/) 目录就是完整的可部署目录，里面的 `NotHuntGod.dll` 与方式二的 DLL 相同。把整个 `dist` 文件夹复制到固定位置，再按方式二的第 3、4 步把其中的 `NotHuntGod.dll` 加入开发插件位置即可。

**不要只复制 `NotHuntGod.dll` 单个文件**：同目录的 `NotHuntGod.json`、`NotHuntGod.deps.json`、`MQTTnet.dll`、`SilverDasher.Weaver.dll`、`Assets/marks/*.webp`、`Data/*.json` 和 `images/icon.png` 都必须保留。

### 依赖

- 国服卫月（XIVLauncherCN）+ Dalamud API 15（开发时使用 Dalamud 15.x / .NET 10）。
- 传送联动需要已安装并启用的 [Lifestream](https://github.com/JoooKiwi/Lifestream)；最近以太之晶逻辑可选依赖 Divination.AetheryteLinkInChat。不装它们时，实时列表、图鉴、成就监控等其余功能仍可使用；设置「关于」页可以查看它们的状态与版本。

## 命令

| 命令 | 作用 |
| --- | --- |
| `/nhg` | 开关主窗口 |
| `/nhg mini` | 打开精简模式小窗 |
| `/nhg refresh` | 立即刷新公开快照 |
| `/nhg settings` | 打开设置窗口 |
| `/nhg help` | 查看命令帮助 |

## 数据来源与隐私

- 默认状态只读取 Garland Nest 的公开 CN 快照 API：`https://nest.garlandtools.cn/api/hunts/snapshot/all`（约每 5 秒），以及其 `history` / `mobs` / `worlds` 接口。读取快照为 GET 请求，不需要账号或 Cookie，也不自建中继。
- **可选上报（默认关闭）**：只有在设置 →「银山雀上报」中勾选「启用银山雀上报」后，才会连接 `nest.garlandtools.cn` 与 `tree.garlandtools.cn`。启用后会上传：角色名、所属世界、当前服务器与位置、附近狩猎怪血量 / 出现与死亡、触发怪击杀记录，以及用于校验的客户端信息；使用银山雀同款握手（随包携带 `SilverDasher.Weaver.dll`）并通过 MQTT over TLS 上传。关闭时不会连接上传服务器，也不会上报任何数据。
- 同一时间建议只在一处运行银山雀上报，避免与 ACT 版银山雀或本插件其他实例重复上报；服务端频率与使用限制以银山雀服务为准。
- 快照只提供位置、HP 百分比与时间戳；不提供排队时间、ETA、剩余击杀时间或在场人数，插件不会编造这些数字。
- “可去”判定为本地辅助结果；跨区默认不作为可去。请自行判断是否前往，并遵守游戏规则与社区礼仪。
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

载入测试只用于验证构造 / Dispose / IPC 调用形态，不能替代真实游戏内验证；当前版本尚未完成真实角色下的全流程实机验收（尤其是游戏内传送和地图链接）。

## 仓库结构

| 路径 | 内容 |
| --- | --- |
| [`pluginmaster.json`](pluginmaster.json) | 卫月 / Dalamud 自定义插件仓库索引 |
| [`plugin/NotHuntGod/`](plugin/NotHuntGod/) | Dalamud 插件源码（C#） |
| [`plugin/tests/`](plugin/tests/) | Preflight 纯 Core 预检、LoadHarness 游戏外加载测试 |
| [`dist/`](dist/) | 可直接导入卫月的 v0.2.01 构建产物与[安装说明](dist/安装说明.txt) |
| [`mockup/`](mockup/) | 单文件 HTML 交互原型（演示数据，可直接用浏览器打开） |
| [`icon/`](icon/) | 原创看板娘「小猎」图标的 PNG / SVG 源文件 |
| [`设计方案_v0.1.md`](设计方案_v0.1.md) | 早期设计稿与路线图（历史文档） |
| [`开发记录.md`](开发记录.md) | 原始开发过程记录（历史文档，可能有过时描述） |
| [`docs/更新记录.txt`](docs/更新记录.txt) | 旧版详细更新记录（历史文档） |

## 已知限制

- 游戏外编译、预检与加载 Harness 已通过；真实游戏角色中的完整界面、Lifestream 传送和带 MapLinkPayload 的默语链接仍需以实机为准。
- 尚未实现：自建中继、小队 / 喊话等公共频道发言、地图标点、手动拖拽排序、A / B 独立详情、多语言等。银山雀上报为可选功能，默认关闭，真实游戏内的上报连接仍需实机验证。
- 怪物外形图来自 FFXIV Console Games Wiki，版权归 Square Enix 及原上传者所有，详见 [`开发记录.md`](开发记录.md) 的来源表与说明；公开发行前请确认素材使用许可，必要时替换为自截或已授权素材。

## 许可证

本项目暂未附开源许可证，默认保留所有权利。第三方游戏素材与数据源的权利归各自权利人所有；本插件与 Square Enix / FFXIV 官方无关。

分发的构建产物包含第三方组件：MQTTnet（Copyright © .NET Foundation and Contributors）与 SilverDasher.Weaver.dll（Copyright © SilverDasher 银山雀儿），其权利归各自权利人所有。
