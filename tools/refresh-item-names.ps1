<#
.SYNOPSIS
    从 poe2db 重新抓取 1.0 国服物品译名，生成 Poe2FilterEditor/Resources/items.json。

.DESCRIPTION
    同一件物品在 poe2db 的 /cn 与 /us 页面使用相同的 slug，因此可以逐条精确配对
    「英文内部名（保留撇号） ↔ 国服中文名」，无需猜测翻译。
    每个类别页只采信与该类别对应的条目（按锚点 CSS class 中的内部类别标识过滤），
    避免职业页附带的技能链接、关联推荐装备混入基底表。
    基底与传奇分开采集，传奇的基底必须能在基底表中找到。

    页面会缓存到临时目录，重复运行时不会重复下载（-CacheDir 可指定缓存目录，-Refresh 强制重新抓取）。

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\refresh-item-names.ps1

.EXAMPLE
    # 忽略缓存重新抓取，不改动已有文件
    powershell -ExecutionPolicy Bypass -File tools\refresh-item-names.ps1 -Refresh -OutputPath "$env:TEMP\items.json"
#>
param(
    [string]$OutputPath,
    [string]$CacheDir = (Join-Path $env:TEMP 'poe2db-cache-1.0'),
    [switch]$Refresh
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot 'Poe2FilterEditor\Resources\items.json'
}

New-Item -ItemType Directory -Force -Path $CacheDir | Out-Null

$dataVersion = '1.0'

# 需要抓取的类别页：
#   Page   poe2db 页面名
#   Class  写入 items.json 的游戏内 Class 英文名
#   Tokens 该类别在物品锚点上使用的内部标识（CSS class 的第二段），仅采信命中的锚点
$pageSpecs = @(
    # 装备
    @{ Page = 'Belts'; Class = 'Belts'; Tokens = @('Belt') },
    @{ Page = 'Amulets'; Class = 'Amulets'; Tokens = @('Amulet') },
    @{ Page = 'Rings'; Class = 'Rings'; Tokens = @('Ring') },
    @{ Page = 'Helmets'; Class = 'Helmets'; Tokens = @('Helmet') },
    @{ Page = 'Body_Armours'; Class = 'Body Armours'; Tokens = @('BodyArmour') },
    @{ Page = 'Gloves'; Class = 'Gloves'; Tokens = @('Gloves') },
    @{ Page = 'Boots'; Class = 'Boots'; Tokens = @('Boots') },
    @{ Page = 'Tower_Shields'; Class = 'Tower Shields'; Tokens = @('TowerShield') },
    @{ Page = 'Crest_Shields'; Class = 'Crest Shields'; Tokens = @('CrestShield') },
    @{ Page = 'Targes'; Class = 'Targes'; Tokens = @('Targe') },
    @{ Page = 'Bucklers'; Class = 'Bucklers'; Tokens = @('Buckler') },
    @{ Page = 'Foci'; Class = 'Foci'; Tokens = @('Focus') },
    @{ Page = 'Quivers'; Class = 'Quivers'; Tokens = @('Quiver') },
    @{ Page = 'Talismans'; Class = 'Talismans'; Tokens = @('Talisman') },
    @{ Page = 'Jewels'; Class = 'Jewels'; Tokens = @('Jewel') },
    @{ Page = 'One_Hand_Axes'; Class = 'One Hand Axes'; Tokens = @('OneHandAxe') },
    @{ Page = 'Two_Hand_Axes'; Class = 'Two Hand Axes'; Tokens = @('TwoHandAxe') },
    @{ Page = 'One_Hand_Swords'; Class = 'One Hand Swords'; Tokens = @('OneHandSword') },
    @{ Page = 'Two_Hand_Swords'; Class = 'Two Hand Swords'; Tokens = @('TwoHandSword') },
    @{ Page = 'One_Hand_Maces'; Class = 'One Hand Maces'; Tokens = @('OneHandMace') },
    @{ Page = 'Two_Hand_Maces'; Class = 'Two Hand Maces'; Tokens = @('TwoHandMace') },
    @{ Page = 'Flails'; Class = 'Flails'; Tokens = @('Flail') },
    @{ Page = 'Bows'; Class = 'Bows'; Tokens = @('Bow') },
    @{ Page = 'Crossbows'; Class = 'Crossbows'; Tokens = @('Crossbow') },
    @{ Page = 'Spears'; Class = 'Spears'; Tokens = @('Spear') },
    @{ Page = 'Quarterstaves'; Class = 'Quarterstaves'; Tokens = @('Warstaff') },
    @{ Page = 'Staves'; Class = 'Staves'; Tokens = @('Staff') },
    @{ Page = 'Wands'; Class = 'Wands'; Tokens = @('Wand') },
    @{ Page = 'Sceptres'; Class = 'Sceptres'; Tokens = @('Sceptre') },
    @{ Page = 'Claws'; Class = 'Claws'; Tokens = @('Claw') },
    @{ Page = 'Daggers'; Class = 'Daggers'; Tokens = @('Dagger') },
    @{ Page = 'Traps'; Class = 'Traps'; Tokens = @('TrapTool') },
    # 消耗品 / 通货 / 钥匙等
    @{ Page = 'Currency'; Class = 'Currency'; Tokens = @('Currency') },
    @{ Page = 'Stackable_Currency'; Class = 'Stackable Currency'; Tokens = @('StackableCurrency') },
    @{ Page = 'Augment'; Class = 'Augment'; Tokens = @('SoulCore') },
    @{ Page = 'Omen'; Class = 'Omen'; Tokens = @('Omen') },
    @{ Page = 'Tablet'; Class = 'Tablet'; Tokens = @('TowerAugmentation') },
    @{ Page = 'Vault_Keys'; Class = 'Vault Keys'; Tokens = @('VaultKey') },
    @{ Page = 'Pinnacle_Keys'; Class = 'Pinnacle Keys'; Tokens = @('PinnacleKeyStackable') },
    @{ Page = 'Life_Flasks'; Class = 'Life Flasks'; Tokens = @('LifeFlask') },
    @{ Page = 'Mana_Flasks'; Class = 'Mana Flasks'; Tokens = @('ManaFlask') },
    @{ Page = 'Charms'; Class = 'Charms'; Tokens = @('UtilityFlask') },
    @{ Page = 'Map_Fragments'; Class = 'Map Fragments'; Tokens = @('MapFragment', 'AtlasCurrency') },
    @{ Page = 'Trial_Coins'; Class = 'Trial Coins'; Tokens = @('ItemisedSanctum') },
    @{ Page = 'Inscribed_Ultimatum'; Class = 'Inscribed Ultimatum'; Tokens = @('UltimatumKey') },
    @{ Page = 'Relics'; Class = 'Relics'; Tokens = @('Relic') },
    @{ Page = 'Incubators'; Class = 'Incubators'; Tokens = @('IncubatorStackable') }
)

# 国服 Class 中文名（取自 poe2db.cn 类别页标题与物品页的 Class 字段）
$classCn = @{
    'Amulets' = '项链'; 'Augment' = '增幅器'; 'Belts' = '腰带'; 'Body Armours' = '护甲'
    'Boots' = '鞋子'; 'Bows' = '弓类'; 'Bucklers' = '轻盾'; 'Charms' = '咒符'
    'Claws' = '爪类'; 'Coin' = '硬币'; 'Crest Shields' = '纹章盾'; 'Crossbows' = '战弩'
    'Currency' = '通货'; 'Daggers' = '匕首'; 'Flails' = '连枷'; 'Foci' = '法器'
    'Gems' = '宝石'; 'Gloves' = '手套'; 'Helmets' = '头盔'; 'Incubators' = '孕育石'
    'Inscribed Ultimatum' = '贪婪战书'; 'Jewels' = '珠宝'; 'Life Flasks' = '生命药剂'
    'Mana Flasks' = '魔力药剂'; 'Map Fragments' = '地图碎片'; 'Omen' = '预兆'
    'One Hand Axes' = '单手斧'; 'One Hand Maces' = '单手锤'; 'One Hand Swords' = '单手剑'
    'Pinnacle Keys' = '巅峰钥匙'; 'Quarterstaves' = '节杖'; 'Quivers' = '箭袋'
    'Relics' = '遗物'; 'Rings' = '戒指'; 'Sceptres' = '权杖'; 'Spears' = '战矛'
    'Stackable Currency' = '可堆叠通货'; 'Staves' = '长杖'; 'Tablet' = '石板'
    'Talismans' = '魔符'; 'Targes' = '圆盾'; 'Tower Shields' = '塔盾'; 'Traps' = '陷阱'
    'Trial Coins' = '试炼硬币'; 'Two Hand Axes' = '双手斧'; 'Two Hand Maces' = '双手锤'
    'Two Hand Swords' = '双手剑'; 'Vault Keys' = '宝库钥匙'; 'Wands' = '法杖'
    'Waystones' = '引路石'
}

# 分类页上抓不到、但过滤器中确实会用的条目
$manualItems = @(
    @{ en = 'Waystone'; cn = '引路石'; class = 'Waystones' },
    @{ en = 'Uncut Skill Gem'; cn = '未切割的技能宝石'; class = 'Gems' },
    @{ en = 'Uncut Support Gem'; cn = '未切割的辅助宝石'; class = 'Gems' },
    @{ en = 'Uncut Spirit Gem'; cn = '未切割的精魂宝石'; class = 'Gems' },
    @{ en = 'Essence'; cn = '精华'; class = 'Stackable Currency' },
    @{ en = 'Rune'; cn = '符文'; class = 'Augment' },
    @{ en = 'Soul Core'; cn = '灵核'; class = 'Augment' },
    @{ en = 'Idol'; cn = '雕像'; class = 'Augment' },
    @{ en = "Prospero's Coin"; cn = '普洛斯彼罗的硬币'; class = 'Coin' }
)

# 类别页的传奇列表里尚未收录、但游戏数据中仍存在的传奇
$manualUniques = @(
    @{ en = 'The Wailing Wall'; cn = '悲泣之壁'; base = 'Effigial Tower Shield'; baseCn = '塑像塔盾' }
)

function Get-PageHtml([string]$locale, [string]$page) {
    $file = Join-Path $CacheDir ($locale + '_' + $page + '.html')
    if ($Refresh -or -not (Test-Path $file) -or (Get-Item $file).Length -lt 20000) {
        $tmp = $file + '.part'
        $ok = $false
        for ($attempt = 1; $attempt -le 6 -and -not $ok; $attempt++) {
            # curl 的连接失败信息写到 stderr，临时放宽错误偏好，避免被 $ErrorActionPreference = 'Stop' 当成终止错误
            $previousPreference = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                $code = & curl.exe -sS --connect-timeout 10 --max-time 45 "https://poe2db.tw/$locale/$page" -H 'User-Agent: Mozilla/5.0' -o $tmp -w '%{http_code}' 2>$null
            }
            finally {
                $ErrorActionPreference = $previousPreference
            }
            $size = if (Test-Path $tmp) { (Get-Item $tmp).Length } else { 0 }
            if ($LASTEXITCODE -eq 0 -and $code -eq '200' -and $size -ge 20000) {
                Move-Item -Force $tmp $file
                $ok = $true
            }
            else {
                if (Test-Path $tmp) { Remove-Item -Force $tmp }
                Start-Sleep -Seconds 1
            }
        }
        if (-not $ok) { throw "下载失败：$locale/$page (HTTP $code)" }
    }

    return [System.IO.File]::ReadAllText($file, [System.Text.Encoding]::UTF8)
}

function ConvertTo-Slug([string]$href) {
    $slug = $href -replace '^/(cn|us)/', ''
    if ($slug -match '[/:?#]') { return '' }
    return $slug
}

function Remove-HtmlTags([string]$text) {
    return ([System.Net.WebUtility]::HtmlDecode(($text -replace '<[^>]+>', ' ')) -replace '\s+', ' ').Trim()
}

$anchorPattern = '<a(?<attrs>[^>]*)>(?<inner>.*?)</a>'
$uniquePattern = '<span class="uniqueName">(?<name>[^<]*)</span>\s*<span class="uniqueTypeLine">(?<base>[^<]*)</span>'
$bases = @{}
$uniques = @{}

foreach ($spec in $pageSpecs) {
    $classEn = $spec.Class
    $tokens = @($spec.Tokens)

    foreach ($locale in @('cn', 'us')) {
        $html = Get-PageHtml $locale $spec.Page

        foreach ($m in [regex]::Matches($html, $anchorPattern, [System.Text.RegularExpressions.RegexOptions]::Singleline)) {
            $attrs = $m.Groups['attrs'].Value
            $href = [regex]::Match($attrs, 'href="([^"]+)"')
            if (-not $href.Success) { continue }

            $slug = ConvertTo-Slug $href.Groups[1].Value
            if ($slug -eq '') { continue }

            $classMatch = [regex]::Match($attrs, 'class="([^"]*)"')
            $cssClass = if ($classMatch.Success) { $classMatch.Groups[1].Value } else { '' }

            if ($cssClass -match '\bUniqueItem\b') {
                $span = [regex]::Match($m.Groups['inner'].Value, $uniquePattern)
                if (-not $span.Success) { continue }
                if (-not $uniques.ContainsKey($slug)) {
                    $uniques[$slug] = @{ enName = ''; cnName = ''; enBase = ''; cnBase = '' }
                }
                $entry = $uniques[$slug]
                if ($locale -eq 'cn') {
                    $entry.cnName = Remove-HtmlTags $span.Groups['name'].Value
                    $entry.cnBase = Remove-HtmlTags $span.Groups['base'].Value
                }
                else {
                    $entry.enName = Remove-HtmlTags $span.Groups['name'].Value
                    $entry.enBase = Remove-HtmlTags $span.Groups['base'].Value
                }
                continue
            }

            if ($cssClass -notmatch '\b(whiteitem|item_currency)\b') { continue }

            $cssTokens = $cssClass -split '\s+'
            $tokenHit = $false
            foreach ($token in $tokens) {
                if ($cssTokens -contains $token) { $tokenHit = $true; break }
            }
            if (-not $tokenHit) { continue }

            $text = Remove-HtmlTags $m.Groups['inner'].Value
            if ($text.Length -eq 0 -or $text -match '^\[DNT') { continue }

            if (-not $bases.ContainsKey($slug)) {
                $bases[$slug] = @{ en = ''; cn = ''; classEn = $classEn }
            }
            $entry = $bases[$slug]
            if ($locale -eq 'cn') { $entry.cn = $text } else { $entry.en = $text }
        }
    }

    Write-Host ("{0,-22} bases={1} uniques={2}" -f $spec.Page, $bases.Count, $uniques.Count)
}

# 合并：只保留中英文都拿到的条目
$items = [ordered]@{}
foreach ($key in ($bases.Keys | Sort-Object)) {
    $b = $bases[$key]
    if ($b.en -eq '' -or $b.cn -eq '' -or $b.en -match '^\[DNT') { continue }
    if ($items.Contains($b.en)) { continue }
    $items[$b.en] = [pscustomobject]@{ en = $b.en; cn = $b.cn; class = $b.classEn }
}
foreach ($m in $manualItems) {
    if (-not $items.Contains($m.en)) { $items[$m.en] = [pscustomobject]$m }
}

$uniqueRows = @()
$seenUnique = @{}
foreach ($key in ($uniques.Keys | Sort-Object)) {
    $u = $uniques[$key]
    if ($u.enName -eq '' -or $u.cnName -eq '' -or $u.enBase -eq '') { continue }
    if ($seenUnique.ContainsKey($u.enName)) { continue }
    $seenUnique[$u.enName] = $true
    $uniqueRows += [pscustomobject]@{ en = $u.enName; cn = $u.cnName; base = $u.enBase; baseCn = $u.cnBase }
}
foreach ($m in $manualUniques) {
    if ($seenUnique.ContainsKey($m.en)) { continue }
    $seenUnique[$m.en] = $true
    $uniqueRows += [pscustomobject]@{ en = $m.en; cn = $m.cn; base = $m.base; baseCn = $m.baseCn }
}

# 传奇的基底必须能在基底表中找到，否则程序加载时无法归类
$missingBases = @()
foreach ($u in $uniqueRows) {
    if (-not $items.Contains($u.base)) { $missingBases += ($u.en + ' -> ' + $u.base) }
}
if ($missingBases.Count -gt 0) {
    throw ("以下传奇的基底不在物品表中：`n" + ($missingBases -join "`n"))
}

# 只输出实际有内容的类别
$usedClasses = @{}
foreach ($i in $items.Values) { $usedClasses[$i.class] = $true }

$classes = @()
foreach ($name in ($usedClasses.Keys | Sort-Object)) {
    $cn = if ($classCn.ContainsKey($name)) { $classCn[$name] } else { $name }
    $classes += [pscustomobject]@{ en = $name; cn = $cn }
}

$itemsSorted = $items.Values | Sort-Object class, cn
$uniquesSorted = $uniqueRows | Sort-Object { $_.cn }

$sb = New-Object System.Text.StringBuilder
$null = $sb.AppendLine('{')
$null = $sb.AppendLine('  "version": "' + $dataVersion + '",')
$null = $sb.AppendLine('  "source": "国服译名 + 基底/传奇数据取自 poe2db.cn 与 poe2db.us（流亡2编年史），' + (Get-Date -Format 'yyyy-MM') + ' 抓取",')
$null = $sb.AppendLine('  "classes": [')
for ($i = 0; $i -lt $classes.Count; $i++) {
    $c = $classes[$i]
    $tail = if ($i -lt $classes.Count - 1) { ',' } else { '' }
    $null = $sb.AppendLine('    { "en": "' + $c.en + '", "cn": "' + $c.cn + '" }' + $tail)
}
$null = $sb.AppendLine('  ],')
$null = $sb.AppendLine('  "items": [')
for ($i = 0; $i -lt $itemsSorted.Count; $i++) {
    $it = $itemsSorted[$i]
    $tail = if ($i -lt $itemsSorted.Count - 1) { ',' } else { '' }
    $null = $sb.AppendLine('    { "en": "' + $it.en + '", "cn": "' + $it.cn + '", "class": "' + $it.class + '" }' + $tail)
}
$null = $sb.AppendLine('  ],')
$null = $sb.AppendLine('  "uniques": [')
for ($i = 0; $i -lt $uniquesSorted.Count; $i++) {
    $u = $uniquesSorted[$i]
    $tail = if ($i -lt $uniquesSorted.Count - 1) { ',' } else { '' }
    $null = $sb.AppendLine('    { "en": "' + $u.en + '", "cn": "' + $u.cn + '", "base": "' + $u.base + '", "baseCn": "' + $u.baseCn + '" }' + $tail)
}
$null = $sb.AppendLine('  ]')
$null = $sb.Append('}')

[System.IO.File]::WriteAllText($OutputPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("写入 {0}：基底 {1} 条，传奇 {2} 件，类别 {3} 个" -f $OutputPath, $itemsSorted.Count, $uniquesSorted.Count, $classes.Count)
