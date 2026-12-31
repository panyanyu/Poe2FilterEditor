# POE2 国服物品过滤器编辑器

一个面向《流放之路 2》国服玩家的 `.filter` 可视化编辑器：**界面显示国服中文名，写进文件的是客户端匹配所需的英文内部名**，导出的过滤器国服 / 国际服通用。支持直接导入和微调 NeverSink 等主流过滤器。

> **直接下载**：[GitHub Latest Release](https://github.com/panyanyu/Poe2FilterEditor/releases/latest)（当前版本 **v1.0.5**）
> Windows x64，解压即用（自包含版无需安装 .NET；也可以下体积更小的框架依赖版 + .NET 8 Desktop Runtime）。
> 更新历史见 [`CHANGELOG.md`](CHANGELOG.md)。

![界面预览](docs/screenshot.png)

## 为什么需要它

手写过滤器时，物品名只能写英文内部名（`BaseType == "Divine Orb"`），但国服玩家并不熟悉英文。这个工具把「中文名 ↔ 英文内部名」的对照内置进来：

- 左侧规则列表直接显示「神圣石」「卡兰德的魔镜」，而不是 `Divine Orb`；
- 属性面板里的物品标签是中文，底层写回英文；
- 未知名称不会被改写，用琥珀色 `?` 标注并提示补录；
- **保留原始相对顺序**：未改动的规则逐字写回；改动过的规则也按原位置保留规则内注释、裸 `#` 行、空行占位与未识别的新指令，不再把注释和未知行统一挤到末尾。

## 功能

**文件与安全保存**

- 打开 / 新建 / 保存 / 另存为 / **把 `.filter` 文件拖进窗口直接打开**（拖拽前先走未保存改动确认）；保留原文件的编码与 BOM（UTF-8、UTF-8 BOM、GBK/ANSI、UTF-16 LE/BE、UTF-32）、CRLF/LF、注释与空行。
- 保存使用「同目录唯一临时文件 + 写盘 Flush + 原子替换（失败回退同卷原子重命名）」，绝不退化为先删再直接覆盖复制；保存前保留并原子更新 `.bak` 备份，备份失败会明确提示。
- 目标文件被其它程序独占锁定时保存失败且原文件内容分毫不动；GBK 遇到无法编码的新字符时不会静默写成 `?`，可确认后转存 UTF-8；状态栏显示真实编码与换行格式。
- **外部文件改动保护**（`FileSystemWatcher` + 磁盘 SHA-256 比对，自动忽略编辑器自身的原子保存）：本地无未保存修改时外部更新自动重载（压入撤销栈可 `Ctrl+Z` 找回重载前状态）；本地有未保存修改时弹窗选择重载或保留（保留时不重复刷屏）；`Ctrl+S` 前若发现磁盘哈希已被外部改动，弹专用三按钮窗口让你选 **覆盖外部文件 / 重新载入 / 另存为新文件**，绝不静默覆盖。
- 撤销回已保存内容或手动改回原值时，标题栏圆点与未保存状态自动恢复干净；撤销跨文件路径恢复（如合并/重载后撤销）也会还原原工作文件路径。
- 记住上次打开的文件与目录，关闭前提示保存；最大化状态、窗口恢复尺寸/位置与栏宽也会记忆。

**上游换版三方合并（自用高频）**

- **首次打开自动记录基线**：从磁盘打开本地 `.filter` 时，自动把当时的原始版本快照存到 `%APPDATA%\Poe2FilterEditor\baselines\`（已存在则不覆盖，保护最初上游版本；测试/非持久化实例使用独立临时目录）。另存为新工作路径时继承原上游基线。
- 左下角「**合并新版上游…**」：选择刚下载的新版上游过滤器后，以「首次基线 B vs 我的工作副本 M（含未保存修改）vs 上游新版 U」做**整条规则粒度三方对比**：按紧邻标题注释优先、条件+动作签名回退匹配规则块；你没改的规则自动跟随上游新版，双方一致只留一份；需拍板的差异（我新增/我修改/我删除/双方冲突）逐条列出并给出默认安全选项（仅我改默认用我的、双方冲突默认用上游新版并红字标出），支持一键“全部用我的 / 全部用上游”与每条规则 M/U 原文双栏对照、原始基线折叠查看。
- 可选处置：`用我的版本`（若我已删则跟随删除）/ `用上游新版`（若上游已删则跟随删除）/ `跳过（不写此规则）`。确认后结果以**保留上游注释/编码/BOM/换行的新工作文档**载入（`FilePath` 为空、标题标脏，保存走另存为，**绝不覆盖刚下载的上游原文件**），一次 `Ctrl+Z` 即可撤销整个合并并还原原工作路径与先前未保存状态；合并成功后基线更新为该上游新版并在下次保存时持久化。

**规则编辑与批量操作**

- 左栏按分组折叠展示（单击分组标题折叠/展开并显示规则数），折叠状态按稳定分组 key 持久化，增删规则导致行号变化后不会错位。紧邻规则上方的注释末行作为该规则标题。
- 规则列表徽标显示中文 `显示` / `隐藏` / `已停用`，副标题完整列出多值稀有度（如 `普通+魔法`）、堆叠、物等、基础防御等关键数值与状态。
- **多选批量编辑**：左栏 `Extended` 多选（支持 Ctrl/Shift 选择与右键保留多选，分组标题行自动剔除），左下或右键菜单可批量 **设为显示 / 隐藏 / 启停 / 删除**（全部一次 `Ctrl+Z` 撤销；单选行为不变）；移动上/下/置顶/置底在多选时禁用。支持单条上移 / 下移 / 置顶 / 置底 / 复制（保留标题与行尾注释）/ 启停 / 删除。
- 属性面板顶部可直接编辑**规则注释标题**（写回紧邻规则的 `#` 注释行），并提供三态切换：**显示 Show** / **隐藏 Hide** / **停用（注释规则，不参与匹配）**。
- **条件**：稀有度（普通/魔法/稀有/传奇 **多选标签 + 比较符下拉**，保留 `Rarity Normal Magic` 等多值写法与原比较符；多条不同比较符的 Rarity 分行成组显示）、物品类别与物品名称（`Class` / `BaseType` **按比较符分组**展示标签与原文预览，增删标签、编辑本组、清空本组或改本组比较符只作用于该组，绝不跨组压平 `==` 与 `!=`），以及 15 项数值条件与 4 项状态条件。底部可追加高级指令（支持 `ItemLevel>=65`、`HasExplicitMod >=2 "..."` 等算符与值无空格写法）；勾选「允许添加尚未收录的新版本原始行」可写入未来版本的新指令。
- **其他已收录条件 / 其他动作闭环**：布尔类其他条件（如 `TwiceCorrupted`、`AlwaysShow`、`IsVaalUnique`、`HasVaalUniqueMod`、`HasImplicitMod`）直接给三态下拉；`Continue` 给专用开关；其余条件与动作支持 **内联单条指令文本编辑**（解析校验通过才写回，原位替换该实例并保留原行尾注释，位置与周围规则行相对顺序不变）与 **按实例移除**（同名多条只删选中的这一条，全部可撤销）。
- **传奇物品**：按中文传奇名挑选（`猎首`、`法师之血`…），写入「基底 + `Rarity Unique`」并列出实际会命中的传奇名单。当当前规则无 `Rarity` 或已是纯 `Unique` 时原地更新；若当前规则已有非纯 `Unique` 稀有度，则**自动复制当前颜色/字号/光柱/图标并在原规则下方新建一条启用的独立传奇规则**，原规则保持不动，可一次撤销。
- **外观**：边框/背景/文字色（官方 **3 参数 RGB 缺省 Alpha**：背景默认 **240**、边框/文字默认 **255**；原本 3 参保持默认透明度写简洁 3 参，显式 4 参或非默认透明度写 4 参；色板 + RGBA 滑块 + HEX 校验），字号 1~45 实时预览，`PlayEffect`（色点、Temp、关闭值 `None`），`MinimapIcon`（含 `Raindrop` 雨滴等全部官方形状矢量预览，支持 `MinimapIcon -1` 关闭）。支持把当前外观批量应用到其它勾选规则。
- **音效**：`CustomAlertSound` / `CustomAlertSoundOptional`（路径、音量 0~300、试听，支持英文分号分隔多文件随机播放并逐个检查、试听取第一个存在文件、`"None"` 关闭）、`PlayAlertSound`（ID 1~16、缺省音量 50 或 `None`）以及位置音效 `PlayAlertSoundPositional`（音效页可整体移除、条件页其他动作里可编辑参数与单条移除）、`DisableDropSoundIfAlertSound` 等动作；`DisableDropSound` 兼容无参及 `True`/`False`。试听按音量缩放（系统 `MediaPlayer` 上限 100%）。
- **常驻地面预览**与右侧文本预览：点击文本反向定位左侧规则；文本预览原位刷新；统一文档撤销栈（连续打字合并、保存处打断、保留焦点与光标）。

**导出与一键同步到游戏**

- 「**导出到游戏目录…**」：沿用原方式弹出另存对话框（导出后当前工作路径切换到导出文件），并默认把规则引用的**相对音效文件**同步复制到目标目录对应相对路径（内容未变化则跳过；严格拒绝绝对路径/盘符/`..` 路径穿越，源文件缺失或复制失败列出明确提示）。
- 「**一键同步到游戏**」：首次弹一次目标文件名确认（默认当前文件名）并把目标完整路径记入 `GameExportTargetPath`；之后点击直接把当前工作副本写入该游戏目标并同步音效，**不切换、不改动当前工作文件路径**（工作文件与目标相同时等价于 `Ctrl+S`）。两者都会给出游戏内下拉刷新步骤。

**校验与改名/旧基底提示（基于真实 NeverSink 校准）**

- 宽容模式只提示、不阻断保存。状态栏区分红=错误、橙=警告、蓝灰=提示；问题面板支持按级别筛选，单击定位规则并自动切页签、清搜索或只展开目标所在折叠分组。
- **54 个官方改名项一键替换**：内置官方 Full Release 公告全部 54 个 `旧名 → 新名` 映射（`FilterCatalog.RenamedBaseTypes`）；规则 `BaseType` 出现旧名时给出可快速修复警告（不再重复刷“未收录”提示），问题面板顶部显示「**一键替换全部旧名**」、每条提示右侧显示「**替换**」按钮——只替换该规则对应的 `BaseType` 值，保留比较符、行位置与行尾注释（若新名已存在自动去重），单次或全部均一次 `Ctrl+Z` 撤销。
- **91 个官方 Removed 旧基底标记**：`items.json` 给官方公告 Removed 92 名中仍存在于基底表的 91 个基底写入 `"removed": true`（`tools/item-supplements.json` 记录全部 92 名供重抓脚本保留标记，补录/导入用户表也不会洗掉该标记）。物品选择器**默认隐藏**这些已移除基底，勾选「显示已移除 / 旧版基底」可查看（排在末尾并带灰色「已移除」徽标）；管理已选时默认隐藏的已选旧基底仍可见可取消；过滤器内已有的旧基底标签显示「已移除」并给出核对警告，绝不自动删改原值。
- 其余降噪：3 参颜色（背景 240）、无空格算符与词缀数量写法、`Sockets >= 5GGG`、`Raindrop`、`MinimapIcon -1`、各类 `None` 关闭值、`BaseArmour` 等不误报；`Currency` 保留类别不误报废弃（`Shields` 拆分仍提示）；停用规则默认不参与错误计数。
- 在本地真实 POE2 NeverSink 1.0.3b（5,575 行）上实测：未修改往返逐字一致；校验为 **0 错误 / 6 警告 / 1 提示**（原校准的 2 条警告含 SAFETYLAYER 兜底提示 + 1 条提示，新增 4 条提示分别对应 NeverSink 中 3 个官方 Removed 仍作传奇基底使用的 `Marching Mace / Plated Vestments / Studded Boots` 所在规则——文案如实说明可能是官方数据冲突，请自行核对，0 条改名警告）；全规则强制 `MarkModified` 重生成再解析条件/动作零丢失、二次写回幂等。

**物品映射表**

- 内置 `Resources/items.json`（同时嵌入程序集作兜底）：**2692 条基底（含 91 个带 `removed` 标记的旧基底）+ 514 件传奇 + 58 个类别**；额外补入 8 个有效类别与 139 个补充映射条目（种子见 `tools/item-supplements.json`）。
- 用户覆盖表默认 `%APPDATA%\Poe2FilterEditor\items.user.json`：补录或导入采用**事务式先原子写盘、后更新内存**；完整持久化自定义类别、物品（含 `removed` 元数据保留）和传奇 `uniques`；损坏时自动隔离备份并回退内置表启动。
- 物品选择器单击整行勾选、搜索切换不丢已选、支持跨搜索「管理已选」与默认隐藏旧基底、未收录名当场补录与 HashSet 索引优化。

## 关于传奇过滤

`.filter` 语法里没有「按传奇名匹配」的通用写法（个别传奇需词缀辅助），通常传奇只能按 **基底（BaseType）+ `Rarity Unique`** 筛选：

```
Show
    Rarity Unique
    BaseType == "Heavy Belt"
```

这会命中所有重革腰带基底上的传奇（猎首、腰际之门等），编辑器会在面板列出实际命中名单，避免误伤。

## 运行与构建

- 需要 .NET 8 桌面运行时（Windows 10 1809+ / Windows 11）；构建需要 .NET 8 SDK（`global.json` 允许向上滚动到更高主版本 SDK）。
- 仓库使用 `NuGet.Config` 固定仅使用 nuget.org 官方源（清除本机 Visual Studio 离线包目录，避免离线包重打包哈希不同），并使用 NuGet 锁文件（`packages.lock.json`），CI 强制 `--locked-mode`。

```powershell
dotnet restore Poe2FilterEditor.sln --locked-mode
dotnet build Poe2FilterEditor.sln -c Release --no-restore
dotnet run --project Poe2FilterEditor -c Release --no-build
```

首次启动（无上次打开记录时）载入 `Samples/xx-1.0.filter` 示例并在顶部显示「示例过滤器」提示横幅，点「另存为我的过滤器…」保存成自己的文件。

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | 新建 / 打开 / 保存（自动提交延迟输入） |
| `Ctrl+Shift+S` | 另存为 |
| `Ctrl+Z` / `Ctrl+Y` | 撤销 / 重做（输入框内同样走文档级撤销，保留光标） |
| `Ctrl+D` | 复制当前规则（含标题注释） |
| `Ctrl+F` / `Esc`（在搜索框内） | 聚焦搜索框 / 清空搜索并离开 |
| `Delete` | 删除当前规则或多选规则（焦点不在右侧属性面板与输入框内时，`Ctrl+Z` 一次撤销） |
| `F5` | 放弃未保存修改并重新载入文件 |

## 测试与自检

```powershell
# 157 个单元 + 真实窗口交互测试（串行执行以防共享 STA/窗口列表互相干扰；不读写你的真实 AppData）
dotnet test Poe2FilterEditor.sln -c Release

# 无界面 XAML/窗口冒烟自检（使用独立临时 AppData，结束后自动清理）
.\Poe2FilterEditor\bin\Debug\net8.0-windows\Poe2FilterEditor.exe --ui-smoke
```

覆盖：示例与 NeverSink 语法构造「解析 → 修改 → 写回」顺序/注释/未知行保留与幂等、全规则强制 `MarkModified` 重生成后条件/动作零丢失与二次写回幂等（含本地存在时的真实 NeverSink 全量压力与 0/6/1 精确校验校准）、多值稀有度与 BaseType/Class 分组隔离、其他条件/动作按实例编辑与删除、Continue 开关、改名快速修复单条/批量去重与撤销、91 个 `removed` 标记默认隐藏/勾选显示与持久化保留、基线快照与三方合并各分支及合并窗口交互、外部文件改动干净/脏自动与手动策略、保存冲突覆盖/重载/另存/取消与真实 `FileSystemWatcher` 防抖、相对音效复制防路径穿越与一键同步免二次弹窗不改工作路径、多选批量显隐/启停/删除一次撤销与剔除分组行、拖拽打开未保存确认、无空格算符与词缀数量/5GGG 引号规则、官方禁用值与背景色默认 Alpha 240、编码与原子保存/备份、映射事务与损坏恢复，以及真实 `MainWindow` 交互测试等（当前整体行覆盖率约 **75.5%**，分支覆盖率约 **66.6%**；行覆盖门禁 65%）。测试项目通过 `DisableTestParallelization` 串行运行并严格隔离非持久化 VM 的 `settings.json` 写入，确保冒烟进程隔离断言稳定。

推送到 `main` 或 PR 会触发 `.github/workflows/build.yml`：锁定模式恢复、0 警告构建、测试与代码覆盖率（行覆盖底线 65%）、隔离 UI 冒烟并上传覆盖率报告。测试项目本身不注入真实弹窗（通过 `UserPromptService.Handler`），CI 不会卡在模态对话框。

## 发布（自动）

推送与 `<Version>` 一致的 tag（如 `v1.0.5`）会触发 `.github/workflows/release.yml`：
校验 tag 与 csproj 版本一致 → 构建/测试 → 发布 framework-dependent 与 self-contained 两个 `win-x64` 压缩包 + `SHA256SUMS.txt` → 读取 `CHANGELOG.md` 对应版本段落创建 GitHub Release 并上传资产。发布包内示例位于 `Samples/xx-1.0.filter`。

手动发布（供调试打包）：

```powershell
dotnet publish Poe2FilterEditor/Poe2FilterEditor.csproj -c Release -r win-x64 --self-contained false -o publish/framework
dotnet publish Poe2FilterEditor/Poe2FilterEditor.csproj -c Release -r win-x64 --self-contained true -o publish/selfcontained
```

## 映射表格式与维护

```json
{
  "version": "1.0",
  "classes": [{ "en": "Stackable Currency", "cn": "可堆叠通货" }],
  "items": [
    { "en": "Divine Orb", "cn": "神圣石", "class": "Stackable Currency" }
  ],
  "uniques": [
    { "en": "Headhunter", "cn": "猎首", "base": "Heavy Belt", "baseCn": "重革腰带" }
  ]
}
```

详细字段与用户覆盖规则见 [`Poe2FilterEditor/Resources/README-items.md`](Poe2FilterEditor/Resources/README-items.md)。

**重新抓取国服译名**：

```powershell
# 默认复用 24 小时内的页面缓存；追加 tools/item-supplements.json 中的补充映射，保证传承宝石/低频类别不丢失
powershell -ExecutionPolicy Bypass -File tools\refresh-item-names.ps1

# 强制重抓并输出到临时文件对比（不覆盖仓库文件）
powershell -ExecutionPolicy Bypass -File tools\refresh-item-names.ps1 -Refresh -OutputPath "$env:TEMP\items.json" -CacheMaxAgeHours 0
```

脚本使用内置 JSON 序列化器与原子替换写文件（UTF-8 无 BOM 输出；脚本本身保留 UTF-8 BOM 兼容 Windows PowerShell 5.1）。若官方新增类别，优先同步脚本 `$pageSpecs` / `$classCn` 或 `tools/item-supplements.json`；`item-supplements.json` 的 `removed` 数组会在重抓输出时自动恢复 `"removed": true` 标记，官方改名项映射在 `FilterCatalog.RenamedBaseTypes` 维护。

## 项目结构

```
Poe2FilterEditor/
├── Models/          规则、有序规则体 BodyEntries、条件、动作、颜色、设置等模型
├── Services/        词法/解析/写回、文件原子读写、物品库、校验、设置、音效同步、基线三方合并服务
├── ViewModels/      主界面（含文档/撤销与工作流分片）、规则（条件/外观音效分片）、物品选择器
├── Views/           主窗口、物品选择器、取色器、设置、三方合并窗口、外部文件冲突确认窗口
├── Themes/          暗黑金主题与控件样式
├── Infrastructure/  MVVM 基础、转换器、批量集合、深色标题栏
├── Resources/       items.json（含内嵌兜底）与说明
├── Samples/         xx-1.0.filter 示例（仅 1.0 示例随发布包分发）
└── Assets/          app.ico 多尺寸图标
Poe2FilterEditor.Tests/  xunit 测试（157 个，串行执行，含 WPF STA 真实窗口交互测试）
tools/                  refresh-item-names.ps1 与 item-supplements.json
```

## 许可与说明

- 本项目代码采用 [MIT License](LICENSE) 开源。物品英文/中文名称数据来自 poe2db 整理，归相应权利人所有。
- 第三方 NeverSink 过滤器归原作者所有，**不随本仓库或发布包分发**；本地参考用的 `NeverSink*.filter` 已在 `.gitignore` 中忽略。第三方过滤器的原许可条款请自行遵守。
- 本项目为玩家自制工具，与 Grinding Gear Games / 腾讯无关。
- 示例中引用的音效文件（`sounds/*.mp3`）不随仓库提供，需自行放入过滤器同目录的 `sounds` 文件夹；程序只做本地存在性提示。
