# 物品中英映射表说明

编辑器的「物品名称」显示国服中文名，写进 `.filter` 文件的仍然是客户端匹配所需的**英文内部名**。对照数据由内置表 `Resources/items.json`（也嵌入在程序集内作兜底）与用户覆盖文件提供。

## 数据来源与优先级

内置表的中文名来自 **poe2db.cn（流亡2编年史）的国服客户端数据**，2026-12 逐页抓取（1.0 版本），按类别页分别采集并过滤锚点类别：
物品页的 `BaseType` / `Class` 字段与页面标题互为印证，例如 `Heavy Belt → 重革腰带`、`Vile Robe → 邪恶束衣`、
`Artificer's Orb → 巧匠石`、`Crimson Iron → 赤红之铁`、`Soul Core of Tacati → 塔卡提的灵核`、`Splintered Tower Shield → 朽木塔盾（塔盾）`、`Body Armours → 护甲`。

优先级：

1. `Resources/items.json` —— 随程序发布的内置表（同时作为 EmbeddedResource 嵌入 exe，外部文件缺失时自动兜底），随新赛季整体更新，并合并 `tools/item-supplements.json` 的补充条目。
2. `%APPDATA%\Poe2FilterEditor\items.user.json` —— 用户覆盖表，界面里「补录」或「导入映射 JSON」写入这里。同名条目以用户表为准。

程序启动时按顺序加载并合并，所以**不需要修改程序目录**也能扩充或纠正译名。

> 1.0 官方过滤器信息（Full Release Item Filter Information，2026-12-10）及 1.0.0c 补丁的变更已反映在表中：
> 盾牌类别拆分为 `Tower Shields → 塔盾`、`Crest Shields → 纹章盾`、`Targes → 圆盾`（`Bucklers → 轻盾` 独立）；
> 改名条目按 1.0 收录（如 `Ancient Greatblade → Chieftain Sword`、`Rune of Acrobatics → Rune of Liberation`），1.0.0c 将
> `Crimson Copper / Crimson Leather / Crimson Silver` 更名为 `Sanguar Resin / Sanguar Thread / Sanguar Oil`（血兽树脂 / 血兽丝线 / 血兽油脂）；
> 符文、灵核、雕像等统一归入 `Augment → 增幅器`，`Divine Orb` 等通货归入 `Stackable Currency → 可堆叠通货`，
> `Currency → 通货` 只保留 `Mystery Leaguestone`、`Coalesced Essence` 两条特殊通货。
> 官方 Full Release 公告 Removed Items 共 **92 个**名称，其中 **91 个**在 poe2db 1.0 基底表中（另外 1 个 `Brutus' Brain` 不在基底表中）。这 91 个条目在 `items.json` 中带 `"removed": true` 标记并保留用于翻译旧过滤器（其中 `Marching Mace`、`Plated Vestments`、`Studded Boots` 3 个仍是特定传奇的基底）。**物品选择器默认隐藏这些已移除基底**，可勾选「显示已移除 / 旧版基底」查看（排在末尾并显示灰色「已移除」徽标）；旧过滤器里已有的标签与文件原值不会被改动，校验给出核对提示。
> 官方公告的 54 个 Renamed Items 已作为旧名 → 新名映射收录在 `FilterCatalog.RenamedBaseTypes`；校验命中旧名时给出「替换 / 一键替换全部旧名」快速修复，写回保持英文新内部名并保留比较符与注释。
> 若过滤器里写了不存在的名字，编辑器会用琥珀色 `?` 标出，但不会改动你的原值。

## 文件格式

```json
{
  "version": "1.0",
  "source": "数据来源说明",
  "classes": [
    { "en": "Stackable Currency", "cn": "可堆叠通货" }
  ],
  "items": [
    { "en": "Divine Orb", "cn": "神圣石", "class": "Stackable Currency" },
    { "en": "Marching Mace", "cn": "行军之锤", "class": "One Hand Maces", "removed": true }
  ],
  "uniques": [
    { "en": "Headhunter", "cn": "猎首", "base": "Heavy Belt", "baseCn": "重革腰带" }
  ]
}
```

字段说明：

| 字段 | 必填 | 说明 |
| --- | --- | --- |
| `classes[].en` | 是 | 游戏内的 Class 英文名，与过滤器里 `Class "…"` 完全一致 |
| `classes[].cn` | 否 | 国服类别中文名，缺省时显示英文 |
| `items[].en` | 是 | 物品英文内部名（BaseType） |
| `items[].cn` | 否 | 国服中文名，缺省时显示英文 |
| `items[].class` | 否 | 所属 Class 英文名，用于筛选与一致性校验 |
| `items[].removed` | 否 | 可选布尔值：官方 Removed Items 清单中的旧基底标记（默认 false；用户补录/导入未带该字段时会保留内置已有的 `removed` 标记） |
| `uniques[].en` | 是 | 传奇英文名（仅用于展示与搜索，不写入过滤器） |
| `uniques[].cn` | 否 | 传奇国服中文名 |
| `uniques[].base` | 是 | 该传奇的基底英文名（BaseType），必须能在 `items` 中找到 |
| `uniques[].baseCn` | 否 | 基底中文名，用于界面提示 |

> 传奇不能按名字写进过滤器：选择传奇时，编辑器写入的是 `Rarity Unique` + 该传奇的 `BaseType`，
> 因此同一基底上的其它传奇也会一起命中；界面会列出实际命中名单。

## 常见操作

- **补录单个名字**：在「添加物品」窗口底部填写英文内部名、中文名与类别，点「补录」。
- **批量导入**：设置 → 导入映射 JSON，选择同格式文件；物品、自定义类别（含中文名）和 `uniques` 传奇会一起合并进用户覆盖文件。导入采用「先原子写用户文件、成功后更新内存」的事务顺序，写盘失败不会污染内存，导入的传奇与无物品自定义类别重启后也不会丢。导入内容不会覆盖内置库的版本号摘要。
- **纠正译名**：只要导入/补录一条同 `en` 的条目即可覆盖内置译名。
- **随赛季更新**：`tools/refresh-item-names.ps1` 会按类别页重新抓取 poe2db 的 cn/us 页面并生成同格式的 `items.json`（页面缓存在 `%TEMP%\poe2db-cache-1.0`，默认 24 小时内复用，加 `-Refresh` 或 `-CacheMaxAgeHours 0` 强制重抓；`-DataVersion` 可指定输出版本字符串）。脚本会自动合并 `tools/item-supplements.json` 中的补充类别、补充基底与 `removed` 名单（官方 Removed 基底在重抓输出中自动重新加上 `"removed": true`），避免分类页抓不到的传承宝石/钥匙/低频类别与旧基底标记在重抓后丢失；若官方过滤器信息出现新类别或新的 Removed/改名清单，也可同步维护脚本里的 `$pageSpecs` / `$classCn`、该补充文件或 `FilterCatalog.RenamedBaseTypes`。也可以用设置里的「导入映射 JSON」只更新部分条目。

## 注意

- 内置译名以 poe2db.cn 的国服数据为准；若与游戏内文本不一致（例如补丁后临时改名），以游戏内为准并补录覆盖。
- 类别中文名同样按国服：`Augment → 增幅器`、`Stackable Currency → 可堆叠通货`、`Tower Shields → 塔盾`、`Crest Shields → 纹章盾`、`Targes → 圆盾`、`Bucklers → 轻盾`、`Traps → 陷阱`、`Flails → 连枷`、`Talismans → 魔符`、`Body Armours → 护甲`、`Bows → 弓类`、`Crossbows → 战弩`、`Spears → 战矛`、`Quarterstaves → 节杖`、`Staves → 长杖`、`Claws → 爪类`、`Life Flasks → 生命药剂`、`Mana Flasks → 魔力药剂`、`Incubators → 孕育石`、`Inscribed Ultimatum → 贪婪战书`、`Trial Coins → 试炼硬币`、`Map Fragments → 地图碎片`、`Relics → 遗物`、`Coin → 硬币`。
- 如果某个英文名在表里查不到，界面会用琥珀色 `?` 标记并显示英文原名，**绝不会**丢失或改写原值。
- 1.0 中少数中文名对应多个英文基底（如「隐士束衣」同时对应 `Anchorite Garb` 与 `Hermit Garb`）；按中文名查询会保留全部条目，补录覆盖按英文名精确匹配并同步更新中文索引。
- 当前数据规模（1.0 基础 + 经 poe2db 逐页核实的 1.0.3b 补充种子）：**2692 条基底、514 件传奇、58 个类别**；传奇装备名放在 `uniques`，`items` 收录的是过滤器 `BaseType` 实际使用的基底名（含技能/传承辅助宝石名、钥匙与符文名）。
- 新增的 8 个补充类别为 `Skill Gems`（技能宝石）、`Support Gems`（辅助宝石）、`Wombgifts`（孕育赠礼）、`Instance Local Items`（副本本地物品）、`Quest Items`（任务物品）、`Fishing Rods`（鱼竿）、`Breachstones`（裂隙石）、`Expedition Logbook`（先祖秘藏日志），均记录在 `tools/item-supplements.json`。
- `Rune`、`Soul Core` 不再作为独立类别，统一归入 `Augment`；`Waystone`、`Idol`、`Rune`、`Soul Core`、`Essence`、三种未切割宝石与 `Prospero's Coin` 由脚本的手工清单补充。
- 用户映射文件损坏时启动不会崩溃，会自动备份为 `items.user.json.corrupt-时间.bak` 并继续使用内置映射表，状态栏显示警告。
- poe2db 类别页尚未列出基底的新传奇（如 `Graveturn Bell`、`Silver Wolves Heirloom`、`Vow of Noama`）暂未收录，待站点补齐后重跑脚本即可；旧版传奇 `The Wailing Wall`（悲泣之壁，基底 `Effigial Tower Shield → 塑像塔盾`）由脚本的手工清单保留。
