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

**规则编辑**

- 规则列表按注释块分组，Show / Hide 徽标区分，支持上移 / 下移 / 复制 / 停用（整块注释）/ 删除。
- 条件：稀有度、物品类别、物品名称、10 项数值条件（物品等级、掉落等级、区域等级、宝石等级、堆叠数量、品质、引路石阶级、已连接插槽、宽高）、4 项状态条件（腐化 / 鉴定 / 镜像 / 附魔），并识别 1.0 的 `Sockets`、`UnidentifiedItemTier`、`TwiceCorrupted`、`AlwaysShow`、`HasVaalUniqueMod` 等条件（只读展示并校验）。
- **传奇物品**：可按中文传奇名挑选（`猎首`、`法师之血`…），编辑器自动写入「基底 + `Rarity Unique`」，并在面板里提示这条规则实际会命中哪些传奇。
- 界面未覆盖的条件与无法识别的行都会原样保留，不会丢失。
- 外观：边框色、背景色、文字色（色板 + RGB 滑块 + HEX + 透明度）、字号、`PlayEffect`、`MinimapIcon`。
- 音效：`CustomAlertSound` 路径 + 音量 + 试听，可一键按中文名生成 `sounds/中文名.mp3`。
- 实时预览右侧同步刷新，点击预览块可反向定位规则；支持撤销 / 重做。

**校验**

底部问题栏汇总：未知指令/类别、`==` / `>=` 等非标准比较符、颜色与字号越界、图标参数错误、音效文件缺失、类别与物品不匹配、规则或相同条件重复、1.0 中已拆分的旧类别（`Shields`）等，双击可定位到对应规则。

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

首次启动会自动载入 1.0 示例 `xx-1.0.filter`（旧的 `xx-0.4.filter` 仍随程序提供，便于对照；打开 0.4 示例时问题栏会提示其中仍使用旧类别 `Currency` / `Shields` 的规则，属预期提示），直接「另存为」即可改成自己的过滤器。

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | 新建 / 打开 / 保存 |
| `Ctrl+Shift+S` | 另存为 |
| `Ctrl+Z` / `Ctrl+Y` | 撤销 / 重做 |
| `Ctrl+D` | 复制当前规则 |
| `Delete` | 删除当前规则 |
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
