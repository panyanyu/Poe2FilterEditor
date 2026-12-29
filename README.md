# POE2 国服物品过滤器编辑器

一个面向《流放之路 2》国服玩家的 `.filter` 可视化编辑器：**界面显示国服中文名，写进文件的是客户端匹配所需的英文内部名**，导出的过滤器国服 / 国际服通用。支持直接导入和微调 NeverSink 等主流过滤器。

> **直接下载**：[GitHub Latest Release](https://github.com/panyanyu/Poe2FilterEditor/releases/latest)（当前版本 **v1.0.4**）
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

- 打开 / 新建 / 保存 / 另存为；保留原文件的编码与 BOM（UTF-8、UTF-8 BOM、GBK/ANSI、UTF-16 LE/BE、UTF-32）、CRLF/LF、注释与空行。
- 保存使用「同目录唯一临时文件 + 写盘 Flush + 原子替换（失败回退同卷原子重命名）」，绝不退化为先删再直接覆盖复制；保存前保留并原子更新 `.bak` 备份，备份失败会明确提示。
- 目标文件被其它程序独占锁定时保存失败且原文件内容分毫不动；GBK 遇到无法编码的新字符时不会静默写成 `?`，可确认后转存 UTF-8；状态栏显示真实编码与换行格式。
- 撤销回已保存内容或手动改回原值时，标题栏圆点与未保存状态自动恢复干净。
- 记住上次打开的文件与目录，关闭前提示保存；最大化状态、窗口恢复尺寸/位置与栏宽也会记忆。

**规则编辑**

- 左栏按分组折叠展示（单击分组标题折叠/展开并显示规则数），折叠状态按稳定分组 key 持久化，增删规则导致行号变化后不会错位。紧邻规则上方的单行注释作为该规则标题。
- 规则列表徽标显示中文 `显示` / `隐藏` / `已停用`，副标题列出堆叠、物等、基础防御等关键数值与状态；支持上移 / 下移 / 置顶 / 置底 / 复制（保留标题与行尾注释）/ 启停 / 删除。
- 属性面板顶部可直接编辑**规则注释标题**（写回紧邻规则的 `#` 注释行），并提供三态切换：**显示 Show** / **隐藏 Hide** / **停用（注释规则，不参与匹配）**。
- **条件**：稀有度、物品类别、物品名称、15 项数值条件（含物品等级、掉落等级、引路石/地图阶级、`UnidentifiedItemTier`、新版 `BaseArmour` / `BaseEvasion` / `BaseEnergyShield` 基础防御等）与 4 项状态条件。支持 `==` 精确 / 隐式包含 / `!=` 排除等比较符——增删标签不会把 `!=` 排除规则改写成包含规则。底部可追加高级指令；未托管条件列出展示，规则内注释与原始行可单条移除；勾选「允许添加尚未收录的新版本原始行」可写入未来版本的新指令。
- **传奇物品**：按中文传奇名挑选（`猎首`、`法师之血`…），写入「基底 + `Rarity Unique`」并列出实际会命中的传奇名单（过滤器语法本身不支持按传奇名直接匹配）。
- **外观**：边框/背景/文字色（支持官方 **3 参数 RGB 缺省 Alpha=255**，不会误读成全透明；色板 + RGBA 滑块与数字输入 + HEX 回车只应用不自动关窗），字号 1~45 实时预览，`PlayEffect`（色点下拉与 Temp），`MinimapIcon`（含 `UpsideDownHouse`、`Kite` 在内的全部形状枚举、中文名与矢量预览）。支持把当前外观批量应用到其它勾选规则（候选覆盖全文档，包含折叠分组里的规则）。
- **音效**：`CustomAlertSound` / `CustomAlertSoundOptional`（路径、音量 0~300、试听）、`PlayAlertSound`（官方 ID 1~16、缺省音量 50）与 `DisableDropSound`（兼容无参及 `True`/`False` 写法）。试听本地音频按音量缩放（系统 `MediaPlayer` 上限 100%，100~300% 增强请进游戏听）。
- **常驻地面预览**与右侧文本预览：点击文本反向定位左侧规则；文本预览原位刷新，不在编辑时频繁跳动滚动位置。支持撤销 / 重做（输入框内外统一文档撤销栈，保留焦点与光标位置，连续打字合并为一次撤销并在保存处打断合并）。

**校验（基于真实 NeverSink 校准）**

- 宽容模式只提示、不阻断保存。状态栏区分红=错误、橙=警告、蓝灰=提示；问题面板支持按级别筛选，单击定位规则并自动切页签、清搜索或只展开目标所在折叠分组。
- 3 参颜色、`==`/`>=`/`!=`/`!`、新版图标形状、`BaseArmour` 等条件不再误报；停用规则默认不参与启用态错误计数；隐式子串 `BaseType` 与部分名称 `Class` 不会当成拼错的完整名报警；宽 BaseType 与窄 Class 白名单的 AND 交集写法不误报类别冲突。
- 在本地真实 POE2 NeverSink 1.0.3b（5,575 行）上实测：未修改往返逐字一致，校验从旧版的 154 错误 / 230 警告 / 158 提示降到 **0 错误 / 2 警告（含 NeverSink 末尾有意保留的 SAFETYLAYER 兜底提示）/ 1 提示**；全量规则重排再解析零丢失、写回幂等。

**物品映射表**

- 内置 `Resources/items.json`（同时嵌入程序集作兜底）：**2692 条基底 + 514 件传奇 + 58 个类别**。在 1.0 数据基础上，额外补入经 poe2db `/cn/` 与 `/us/` 物品页逐一核实的 8 个有效类别与 139 个传承宝石、技能/辅助宝石、钥匙、符文等条目（种子见 `tools/item-supplements.json`）。
- 用户覆盖表默认 `%APPDATA%\Poe2FilterEditor\items.user.json`：
  - 界面补录或「导入映射 JSON」采用**事务式先原子写盘、后更新内存**，写盘失败不会污染内存；
  - 完整持久化用户自定义类别（含中文名）、物品和传奇 `uniques`，重启后不丢失；
  - 用户文件损坏时自动复制为 `.corrupt-时间.bak` 隔离备份并回退内置表继续启动，状态栏给出警告。
- 物品选择器单击整行勾选、搜索切换不丢已选、支持跨搜索「管理已选」、未收录名当场补录（写盘失败弹明确提示且不勾选）、批量替换/清空与大数据量 HashSet 索引优化。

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
| `Delete` | 删除当前规则（焦点不在右侧属性面板与输入框内时，`Ctrl+Z` 可撤销） |
| `F5` | 放弃未保存修改并重新载入文件 |

## 测试与自检

```powershell
# 117 个单元 + 真实窗口交互测试（使用独立内存配置，不读写你的 AppData）
dotnet test Poe2FilterEditor.sln -c Release

# 无界面 XAML/窗口冒烟自检（使用独立临时 AppData，结束后自动清理）
.\Poe2FilterEditor\bin\Debug\net8.0-windows\Poe2FilterEditor.exe --ui-smoke
```

覆盖：示例与 NeverSink 语法构造「解析 → 修改 → 写回」顺序/注释/未知行保留与幂等、停用草稿与连续注释块切分、引号/反斜杠/井号词法边界、GBK/UTF-16/UTF-32/UTF-8-BOM 编码往返、文件锁与备份与不可编码字符保护、3 参颜色透明度、比较符保留、映射导入/补录事务持久化与损坏恢复、撤销脏标记、行号一致性、真实 `MainWindow` 中 Delay/LostFocus 输入保存提交与取色器输入校验等。

推送到 `main` 或 PR 会触发 `.github/workflows/build.yml`：锁定模式恢复、0 警告构建、测试与代码覆盖率（行覆盖底线 65%）、隔离 UI 冒烟并上传覆盖率报告。测试项目本身不注入真实弹窗（通过 `UserPromptService.Handler`），CI 不会卡在模态对话框。

## 发布（自动）

推送与 `<Version>` 一致的 tag（如 `v1.0.4`）会触发 `.github/workflows/release.yml`：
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

脚本使用内置 JSON 序列化器与原子替换写文件（UTF-8 无 BOM 输出；脚本本身保留 UTF-8 BOM 兼容 Windows PowerShell 5.1）。若官方新增类别，优先同步脚本 `$pageSpecs` / `$classCn` 或 `tools/item-supplements.json`。

## 项目结构

```
Poe2FilterEditor/
├── Models/          规则、有序规则体 BodyEntries、条件、动作、颜色、设置等模型
├── Services/        词法/解析/写回、文件原子读写、物品库、校验、设置、用户提示服务
├── ViewModels/      主界面（含文档/撤销分片）、规则（条件/外观音效分片）、物品选择器
├── Views/           主窗口、物品选择器、取色器、设置
├── Themes/          暗黑金主题与控件样式
├── Infrastructure/  MVVM 基础、转换器、批量集合、深色标题栏
├── Resources/       items.json（含内嵌兜底）与说明
├── Samples/         xx-1.0.filter 示例（仅 1.0 示例随发布包分发）
└── Assets/          app.ico 多尺寸图标
Poe2FilterEditor.Tests/  xunit 测试（117 个，含 WPF STA 真实窗口交互测试）
tools/                  refresh-item-names.ps1 与 item-supplements.json
```

## 许可与说明

- 本项目代码采用 [MIT License](LICENSE) 开源。物品英文/中文名称数据来自 poe2db 整理，归相应权利人所有。
- 第三方 NeverSink 过滤器归原作者所有，**不随本仓库或发布包分发**；本地参考用的 `NeverSink*.filter` 已在 `.gitignore` 中忽略。第三方过滤器的原许可条款请自行遵守。
- 本项目为玩家自制工具，与 Grinding Gear Games / 腾讯无关。
- 示例中引用的音效文件（`sounds/*.mp3`）不随仓库提供，需自行放入过滤器同目录的 `sounds` 文件夹；程序只做本地存在性提示。
