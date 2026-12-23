# 物品中英映射表说明

编辑器的「物品名称」显示国服中文名，写进 `.filter` 文件的仍然是客户端匹配所需的**英文内部名**。这份对照数据全部由本文件（`Resources/items.json`）与用户覆盖文件提供。

## 数据来源与优先级

内置表的中文名来自 **poe2db.cn（流亡2编年史）的国服客户端数据**，2026-12 逐页抓取（1.0 版本），按类别页分别采集并过滤锚点类别：
物品页的 `BaseType` / `Class` 字段与页面标题互为印证，例如 `Heavy Belt → 重革腰带`、`Vile Robe → 邪恶束衣`、
`Artificer's Orb → 巧匠石`、`Crimson Iron → 赤红之铁`、`Soul Core of Tacati → 塔卡提的灵核`、`Splintered Tower Shield → 朽木塔盾（塔盾）`、`Body Armours → 护甲`。

优先级：

1. `Resources/items.json` —— 随程序发布的只读内置表，随新赛季整体更新。
2. `%APPDATA%\Poe2FilterEditor\items.user.json` —— 用户覆盖表，界面里「补录」或「导入映射 JSON」写入这里。同名条目以用户表为准。

程序启动时按顺序加载并合并，所以**不需要修改程序目录**也能扩充或纠正译名。

> 1.0 官方过滤器信息（Full Release Item Filter Information，2026-12-10）及 1.0.0c 补丁的变更已反映在表中：
> 盾牌类别拆分为 `Tower Shields → 塔盾`、`Crest Shields → 纹章盾`、`Targes → 圆盾`（`Bucklers → 轻盾` 独立）；
> 改名条目按 1.0 收录（如 `Ancient Greatblade → Chieftain Sword`、`Rune of Acrobatics → Rune of Liberation`），1.0.0c 将
> `Crimson Copper / Crimson Leather / Crimson Silver` 更名为 `Sanguar Resin / Sanguar Thread / Sanguar Oil`（血兽树脂 / 血兽丝线 / 血兽油脂）；
> 符文、灵核、雕像等统一归入 `Augment → 增幅器`，`Divine Orb` 等通货归入 `Stackable Currency → 可堆叠通货`，
> `Currency → 通货` 只保留 `Mystery Leaguestone`、`Coalesced Essence` 两条特殊通货。
> 官方列为 Removed 的 91 个基底在 poe2db 1.0 基础数据中仍然存在（其中 3 个仍是传奇基底），映射表保留它们以便翻译旧 / 标准过滤器，编写新过滤器时请勿再选用。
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
    { "en": "Heavy Belt", "cn": "重革腰带", "class": "Belts" }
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
| `uniques[].en` | 是 | 传奇英文名（仅用于展示与搜索，不写入过滤器） |
| `uniques[].cn` | 否 | 传奇国服中文名 |
| `uniques[].base` | 是 | 该传奇的基底英文名（BaseType），必须能在 `items` 中找到 |
| `uniques[].baseCn` | 否 | 基底中文名，用于界面提示 |

> 传奇不能按名字写进过滤器：选择传奇时，编辑器写入的是 `Rarity Unique` + 该传奇的 `BaseType`，
> 因此同一基底上的其它传奇也会一起命中；界面会列出实际命中名单。

## 常见操作

- **补录单个名字**：在「添加物品」窗口底部填写英文内部名、中文名与类别，点「补录」。
- **批量导入**：设置 → 导入映射 JSON，选择同格式文件；导入内容会合并进用户覆盖文件。
- **纠正译名**：只要导入/补录一条同 `en` 的条目即可覆盖内置译名。
- **随赛季更新**：`tools/refresh-item-names.ps1` 会按类别页重新抓取 poe2db 的 cn/us 页面并生成同格式的 `items.json`（页面缓存在 `%TEMP%\poe2db-cache-1.0`，加 `-Refresh` 强制重抓；若官方过滤器信息出现新类别，需要同步维护脚本里的 `$pageSpecs` / `$classCn`）。也可以用设置里的「导入映射 JSON」只更新部分条目。

## 注意

- 内置译名以 poe2db.cn 的国服数据为准；若与游戏内文本不一致（例如补丁后临时改名），以游戏内为准并补录覆盖。
- 类别中文名同样按国服：`Augment → 增幅器`、`Stackable Currency → 可堆叠通货`、`Tower Shields → 塔盾`、`Crest Shields → 纹章盾`、`Targes → 圆盾`、`Bucklers → 轻盾`、`Traps → 陷阱`、`Flails → 连枷`、`Talismans → 魔符`、`Body Armours → 护甲`、`Bows → 弓类`、`Crossbows → 战弩`、`Spears → 战矛`、`Quarterstaves → 节杖`、`Staves → 长杖`、`Claws → 爪类`、`Life Flasks → 生命药剂`、`Mana Flasks → 魔力药剂`、`Incubators → 孕育石`、`Inscribed Ultimatum → 贪婪战书`、`Trial Coins → 试炼硬币`、`Map Fragments → 地图碎片`、`Relics → 遗物`、`Coin → 硬币`。
- 如果某个英文名在表里查不到，界面会用琥珀色 `?` 标记并显示英文原名，**绝不会**丢失或改写原值。
- 1.0 中少数中文名对应多个英文基底（如「隐士束衣」同时对应 `Anchorite Garb` 与 `Hermit Garb`）；按中文名查询会保留全部条目，补录覆盖按英文名精确匹配并同步更新中文索引。
- 数据规模（1.0）：2553 条基底、514 件传奇、50 个类别；`items` 里不再混入传奇名或技能名，传奇统一放在 `uniques`。
- `Rune`、`Soul Core` 不再作为独立类别，统一归入 `Augment`；`Waystone`、`Idol`、`Rune`、`Soul Core`、`Essence`、三种未切割宝石与 `Prospero's Coin` 由脚本的手工清单补充。
- poe2db 类别页尚未列出基底的新传奇（如 `Graveturn Bell`、`Silver Wolves Heirloom`、`Vow of Noama`）暂未收录，待站点补齐后重跑脚本即可；旧版传奇 `The Wailing Wall`（悲泣之壁，基底 `Effigial Tower Shield → 塑像塔盾`）由脚本的手工清单保留。
