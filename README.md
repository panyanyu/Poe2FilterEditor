# POE2 国服物品过滤器编辑器

一个面向《流放之路 2》国服玩家的 `.filter` 可视化编辑器：**界面全部显示国服中文名，写进文件的是客户端匹配所需的英文内部名**，导出的过滤器国际服 / 国服通用。

> **直接下载**：[v1.0.0 发布页](https://github.com/panyanyu/Poe2FilterEditor/releases/latest)
> Windows x64，解压即用（自包含版无需安装 .NET；也可以下体积更小的框架依赖版 + .NET 8 Desktop Runtime）

![界面预览](docs/screenshot.png)

## 为什么需要它

手写过滤器时，物品名只能写英文内部名（`BaseType "Divine Orb"`），但国服玩家并不熟悉这些英文。这个工具把「中文名 ↔ 英文内部名」的对照内置进来：

- 左侧规则列表直接显示「神圣石」「卡兰德的魔镜」，而不是 `Divine Orb`；
- 属性面板里的物品标签是中文，底层写回英文；
- 未知名称不会被改写，只会用琥珀色 `?` 标注并提示补录。

## 功能

**文件**

- 打开 / 新建 / 保存 / 另存为；保留原文件的 BOM、CRLF/LF、4 空格缩进、注释与空行。
- 未改动的规则原样写回，编辑过的规则才重新排版，避免「打开即产生大量 diff」。
- 保存采用「临时文件 + 原子替换」，并自动生成 `.bak` 备份。
- 记住上次打开的文件与目录，未保存时标题栏显示圆点，关闭前提示保存。
- 左下角一键「导出到游戏目录…」（可在「设置」里指定游戏过滤器目录，默认自动识别 `Documents` 下的 `Path of Exile 2`），导出后给出游戏内 `选项 → 界面 → 物品过滤器` 的选择/重选生效指引；也可「打开目录」直接定位文件。

**规则编辑**

- 左栏按分组折叠展示（单击分组标题折叠/展开，显示组内规则数；紧邻规则上方的单行注释作为该规则标题，不再重复占一行分组标题）。
- 规则列表徽标显示中文 `显示` / `隐藏` / `已停用`，副标题直接列出堆叠、物等等关键数值与状态条件，避免同物品不同层级的规则难以区分；卡片带边框配色指示条。支持上移 / 下移 / 置顶 / 置底 / 复制 / 启停 / 删除（含左下角中文按钮与右键菜单）。
- 面板顶部常驻三态切换：**显示 Show**（游戏内显示）/ **隐藏 Hide**（游戏内隐藏标签）/ **停用（注释规则，不参与匹配）**，并配说明区分 Hide 与停用。
- 条件：稀有度、物品类别、物品名称（默认 `BaseType ==` 精确匹配，可勾选切换为包含匹配；多行 `BaseType`/`Class` 合并展示与编辑；点击标签可批量编辑整组，点 `✕` 移除单个）、11 项数值条件（含物品等级、掉落等级、引路石阶级、`UnidentifiedItemTier` 等，悬停看中文说明）与 4 项状态条件。底部支持直接追加 `Sockets`、`HasExplicitMod` 等高级条件指令；未托管但生效的动作（如 `Continue`）也会明确列出。
- **传奇物品**：可按中文传奇名挑选（`猎首`、`法师之血`…），编辑器自动写入「基底 + `Rarity Unique`」，并在面板里提示这条规则实际会命中哪些传奇。
- 界面未覆盖的条件与无法识别的行都会原样保留，不会丢失。
- 外观：边框色、背景色、文字色（色板 + RGBA 滑块与数字输入 + HEX + 带中文说明的预设色）、字号（1~45 实时预览、非法输入标红）、`PlayEffect`（含色点下拉与 Temp 说明）、`MinimapIcon`（图形预览下拉）。支持一键把当前外观批量应用到其它勾选规则（一次撤销即可回退）。
- 音效：同时支持自定义音效 `CustomAlertSound`（路径 + 音量 0~300 + 按音量试听）与游戏内置提示音 `PlayAlertSound`（音效 ID + 音量，NeverSink 主流写法不会再显示成「未设置」），以及 `DisableDropSound` 开关；「移除全部提示音」会同时清掉内置与自定义音效。
- 面板顶部常驻「地面预览」条：在条件/外观/音效任一页都能看到实际配色、字号比例、光柱色、小地图图形与提示音标记。右侧文本预览随选中规则高亮并反向滚动左侧列表；支持撤销 / 重做（保持当前选中位置，连续打字合并为一次撤销）。

**校验**

- 状态栏按严重级别区分计数与颜色（红=错误、橙=警告、蓝灰=仅提示，不再把官方标准比较符 `==` / `>=` 误报为「非标准」）。
- 问题面板支持按「错误与警告 / 全部（含提示）/ 仅错误」筛选，单击问题即可定位到规则并自动切到对应页签（若规则被搜索或折叠隐藏会自动展开定位）。
- 汇总未知指令/类别、无条件通配规则警告、颜色与字号越界、图标参数错误、音量超出 0~300、音效文件本地缺失提示、类别与物品不匹配、重复条件，以及 1.0 中已拆分/变更的旧类别（`Shields`、`Currency`）；同一未收录英文基底在问题列表中去重只提示一次。

**物品映射表**

- 内置 `Resources/items.json`：**2553 条基底 + 514 件传奇 + 50 个类别**（1.0 数据），覆盖可堆叠通货、增幅器（符文 / 灵核 / 雕像）、预兆、石板、钥匙、生命 / 魔力药剂与全部装备基底（含塔盾、纹章盾、圆盾、陷阱、连枷、剑类等 1.0 新类别）。
- 中英文名直接取自 **poe2db.cn 与 poe2db.us 的国服数据**（2026-12 逐页抓取；按类别页过滤锚点，避免把技能链接混进基底表），例如 `Heavy Belt → 重革腰带`、`Crimson Iron → 赤红之铁`、`Splintered Tower Shield → 朽木塔盾`、`Soul Core of Tacati → 塔卡提的灵核`；英文名保留撇号等原始字符，可直接写进过滤器。
- 按 1.0 官方过滤器信息（Full Release Item Filter Information）与 1.0.0c 补丁更新：盾牌类别拆分为 `Tower Shields → 塔盾`、`Crest Shields → 纹章盾`、`Targes → 圆盾`；`Crimson Copper / Crimson Leather / Crimson Silver` 更名为 `Sanguar Resin / Sanguar Thread / Sanguar Oil`（血兽树脂 / 血兽丝线 / 血兽油脂）；符文、灵核、雕像统一归入 `Augment → 增幅器`，`Divine Orb` 等通货归入 `Stackable Currency → 可堆叠通货`。
- 官方 1.0 过滤器信息中列为已移除的 91 个基底在 poe2db 1.0 基础数据中仍然存在（其中 3 个仍是传奇基底），映射表保留这些名字用于翻译旧 / 标准过滤器；编写新过滤器时请不要再选用它们。
- 用户覆盖表 `%APPDATA%\Poe2FilterEditor\items.user.json`：界面里补录、或从设置里导入 JSON，同名条目优先；国服临时改名时无需等待程序更新。

### 关于传奇过滤

`.filter` 语法里没有「按传奇名匹配」这种写法，传奇只能用 **基底（BaseType）+ `Rarity Unique`** 来筛选。所以选择 `猎首` 时会写入：

```
Show
    Rarity Unique
    BaseType "Heavy Belt"
```

这会命中**所有**重革腰带基底上的传奇（猎首、腰际之门、泽佛伊的本源…），编辑器会在规则面板列出实际命中名单，避免误伤。要精确到单件，需要再加词缀等条件，或在游戏内自行确认。

## 运行

需要 .NET 8 桌面运行时（Windows 10 1809+ / Windows 11）。

```powershell
# 构建
dotnet build Poe2FilterEditor.sln

# 运行
dotnet run --project Poe2FilterEditor
```

首次启动（无上次打开记录时）会载入 1.0 示例 `xx-1.0.filter`，并在面板顶部显示醒目的「示例过滤器」提示横幅，点「另存为我的过滤器…」即可保存成自己的文件（旧的 `xx-0.4.filter` 仍随程序提供，打开时问题栏会提示其中使用旧类别 `Currency` / `Shields` 的规则）。

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | 新建 / 打开 / 保存 |
| `Ctrl+Shift+S` | 另存为 |
| `Ctrl+Z` / `Ctrl+Y` | 撤销 / 重做（保持当前规则位置） |
| `Ctrl+D` | 复制当前规则 |
| `Ctrl+F` / `Esc`（在搜索框内） | 聚焦搜索框 / 清空搜索 |
| `Delete` | 删除当前规则（`Ctrl+Z` 可撤销） |
| `F5` | 重新载入文件 |

## 映射表格式

```json
{
  "version": "1.0",
  "classes": [{ "en": "Stackable Currency", "cn": "可堆叠通货" }],
  "items": [
    { "en": "Divine Orb", "cn": "神圣石", "class": "Stackable Currency" },
    { "en": "Splintered Tower Shield", "cn": "朽木塔盾", "class": "Tower Shields" }
  ],
  "uniques": [
    { "en": "Headhunter", "cn": "猎首", "base": "Heavy Belt", "baseCn": "重革腰带" }
  ]
}
```

详细说明见 [`Poe2FilterEditor/Resources/README-items.md`](Poe2FilterEditor/Resources/README-items.md)。

## 项目结构

```
Poe2FilterEditor/
├── Models/          规则、条件、动作、颜色等数据模型
├── Services/        解析器、写回器、物品库、校验、文件读写、设置
├── ViewModels/      主界面、规则、物品选择器
├── Views/           主窗口、物品选择器、取色器、设置
├── Themes/          暗黑金主题与控件样式
├── Infrastructure/  MVVM 基础、转换器、深色标题栏
└── Resources/       items.json 及说明
Poe2FilterEditor.Tests/  xunit 测试（解析往返、物品库、视图模型行为）
```

## 测试

```powershell
dotnet test Poe2FilterEditor.sln                      # 单元测试（64 个）
.\Poe2FilterEditor\bin\Debug\net8.0-windows\Poe2FilterEditor.exe --ui-smoke   # 无界面 XAML 自检
```

覆盖：示例过滤器「解析 → 写回」零丢失往返、多值条件与行尾注释、停用规则与规则内空白行/注释等解析边界、非标准比较符归一化、GBK/UTF-16/UTF-8-BOM 编码往返、保存后重载、映射表双向查询与数据完整性（含中文重名）、传奇基底关联、选择器跨筛选勾选、规则标签增删与颜色修改，以及 1.0 示例的全量译名 / 类别一致性、已废弃 `Shields` 类别提示、多类别校验、重复条件与 1.0 新条件校验等。

推送到 GitHub 后会由 `.github/workflows/build.yml` 自动执行 build + test + UI 冒烟。

## 维护

- **更新物品译名**：`powershell -ExecutionPolicy Bypass -File tools\refresh-item-names.ps1`，按类别页从 poe2db 的 cn/us 页面重新生成 `Resources/items.json`（中英文按 slug 精确配对，只采信该类别对应的条目）。页面缓存在 `%TEMP%\poe2db-cache-1.0`，加 `-Refresh` 可忽略缓存强制重抓，`-OutputPath` 可输出到别处对比。

## 说明

- 本项目为玩家自制工具，与 Grinding Gear Games / 腾讯无关。
- 示例中引用的音效文件（`sounds/*.mp3`）不随仓库提供，需自行放入过滤器同目录的 `sounds` 文件夹；程序只做存在性提示。
