# 我不是猎神 · 动漫图标「小猎」

![图标预览](icon-preview.png)

## 设计

- **看板娘「小猎」**：蜜桃橘短发、金色猫耳狩猎兜帽、金瞳、小虎牙和一颗金色星星发卡；表情是略带得意的“不是猎神”小表情。
- 胸针和领口是这只插件自己的 **S 级徽记**；金色圆环像猎场地图上的定位圈，四角小金点 / 星芒是桌面状态灯的视觉延伸。
- 背景用界面同款的墨青 + 暗纹，外圈为细金框；小尺寸（64 / 32）仍能读到猫耳、橘发、金瞳和 S 胸针。
- 原创矢量绘制，没有使用第三方角色、同人图或生成图片；`NOT HUNT GOD` 文字只作小尺寸 maker's mark。

## 颜色

| 用途 | 色值 |
|---|---|
| 墨青背景 | `#122832` → `#070E17` |
| 金边 / 胸针 / 星芒 | `#FFF2BE` → `#F0C56D` → `#CC9148` → `#A56535` |
| 蜜桃橘头发 | `#FFC593` → `#E78969` → `#B54E52` |
| 金瞳 | `#76321C` → `#D97627` → `#F6B547` → `#FFE49A` |
| 猫耳兜帽 | `#32616A` → `#1B3F4B` → `#102832` |
| 毛领 | `#FFF6E5` → `#D9C2A3` |

## 文件

| 文件 | 用途 |
|---|---|
| `icon.svg` | 可编辑矢量源文件（512 × 512 viewBox） |
| `icon-512.png` | 母版，512 × 512；卫月 `images/icon.png` 的来源 |
| `icon-256.png` / `icon-128.png` / `icon-64.png` / `icon-32.png` | 小尺寸预览 / 备用 |
| `icon-preview.png` | 尺寸对照表 |
| `render.html` / `render.ps1` | Edge 无头渲染脚本（Windows） |

卫月本地插件图标按约定放在插件目录的 `images/icon.png`；`dist/images/icon.png` 已经是最终 512 版。设置窗口“关于”页使用同一文件：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File icon\render.ps1 -OutFile icon-512.png
```
