using System;
using System.Collections.Generic;
using System.Linq;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 过滤器语法与内容校验（宽容模式：只提示，不阻断保存）。
    /// 默认跳过已停用（注释）规则，避免停用草稿和废弃块污染错误计数。
    /// </summary>
    public static class ValidationService
    {
        public static List<ValidationIssue> Validate(
            FilterDocument document, ItemDatabase database, string? soundRoot, bool includeDisabledRules = false)
        {
            FilterWriter.UpdateLineNumbers(document);

            var issues = new List<ValidationIssue>();
            var signatures = new Dictionary<string, FilterRule>(StringComparer.Ordinal);

            foreach (var rule in document.Rules)
            {
                if (rule.IsDisabled && !includeDisabledRules)
                {
                    continue;
                }

                ValidateRule(rule, document, database, soundRoot, issues);

                if (rule.IsDisabled)
                {
                    continue;
                }

                var signature = rule.Signature();
                if (signatures.TryGetValue(signature, out var first))
                {
                    issues.Add(new ValidationIssue(IssueSeverity.Info,
                        $"与第 {first.LineNumber} 行的启用规则条件完全相同，可能被前面的规则覆盖。", rule));
                }
                else
                {
                    signatures[signature] = rule;
                }
            }

            // 未收录基底提示按名称去重：同一值在不同层级重复出现时只提示一次。
            var deduped = new List<ValidationIssue>(issues.Count);
            var seenUnknownBases = new HashSet<string>(StringComparer.Ordinal);
            foreach (var issue in issues)
            {
                if (issue.Message.StartsWith("物品名「", StringComparison.Ordinal) && !seenUnknownBases.Add(issue.Message))
                {
                    continue;
                }

                deduped.Add(issue);
            }

            return deduped
                .OrderBy(i => i.Severity == IssueSeverity.Error ? 0 : i.Severity == IssueSeverity.Warning ? 1 : 2)
                .ThenBy(i => i.LineNumber)
                .ToList();
        }

        private static void ValidateRule(FilterRule rule, FilterDocument document, ItemDatabase database,
            string? soundRoot, List<ValidationIssue> issues)
        {
            var extraStatements = rule.EffectiveExtraStatements().ToList();
            if (rule.Conditions.Count == 0 && extraStatements.Count == 0 && !rule.IsDisabled)
            {
                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                    "启用规则没有任何过滤条件，会命中所有掉落（通配规则，常用于 NeverSink 末尾兜底，请确认是否有意保留）。", rule));
            }

            // 同一关键字 + 同一比较符重复出现时才提示（ItemLevel >= 50 / ItemLevel < 60 这类区间写法是合法的）
            var duplicateConditions = rule.Conditions
                .Where(c => !c.Keyword.Equals("BaseType", StringComparison.OrdinalIgnoreCase))
                .GroupBy(c => (Keyword: c.Keyword.ToUpperInvariant(), c.Op))
                .Where(g => g.Count() > 1)
                .Select(g => g.First())
                .ToList();
            foreach (var condition in duplicateConditions)
            {
                var op = condition.Op == CompareOp.Implicit ? string.Empty : " " + condition.OpSymbol;
                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                    $"同一规则中重复出现相同条件「{FilterCatalog.ChineseOfCondition(condition.Keyword)}{op}」，建议合并为一条。", rule));
            }

            // 未收录的新指令保存在 ExtraLines：统一报告一次未识别提示（ExtraLines 内的注释/空行不在 EffectiveExtraStatements 中）。
            foreach (var extra in extraStatements)
            {
                var tokens = FilterLexer.Tokenize(extra).Tokens;
                var keyword = tokens.Count > 0 ? tokens[0] : extra.Trim();
                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                    $"未识别的条件/指令「{keyword}」，将按原始行保留。", rule));
            }

            var totalExactBases = rule.FindConditions("BaseType").Where(c => c.Op == CompareOp.Equal)
                .SelectMany(c => c.Values).Distinct(StringComparer.OrdinalIgnoreCase).Count();

            foreach (var condition in rule.Conditions)
            {
                if (!condition.IsKnown)
                {
                    issues.Add(new ValidationIssue(IssueSeverity.Warning, $"未识别的条件「{condition.Keyword}」，将原样保留。", rule));
                    continue;
                }

                switch (condition.Keyword.ToUpperInvariant())
                {
                    case "BASETYPE":
                    {
                        // 官方改名提示同时覆盖 == 与隐式匹配：命中已知旧名时给可一键修复警告，不再重复刷“未收录”提示。
                        foreach (var rawValue in condition.Values)
                        {
                            if (FilterCatalog.RenamedBaseTypes.TryGetValue(rawValue.Trim(), out var renamedTo))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    $"物品名「{rawValue}」在 1.0 中已改名为「{renamedTo}」，旧名可能无法命中（可点右侧「替换」或上方一键替换全部）。", rule)
                                {
                                    QuickFixKind = "RenameBaseType",
                                    QuickFixFrom = rawValue,
                                    QuickFixTo = renamedTo
                                });
                            }
                        }

                        // 只有 == 精确匹配才能按完整基底名查映射表；隐式值常是 "Legacy of" 这类子串前缀。
                        if (condition.Op != CompareOp.Equal)
                        {
                            break;
                        }

                        var classConditions = rule.FindConditions("Class").ToList();
                        foreach (var value in condition.Values)
                        {
                            var isRenamed = FilterCatalog.RenamedBaseTypes.ContainsKey(value.Trim());
                            var entry = database.Lookup(value);
                            if (entry.IsUnknown && !isRenamed)
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Info,
                                    $"物品名「{value}」不在内置国服映射表中，界面会显示英文原名。", rule));
                            }

                            if (entry.IsRemoved)
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    $"基底「{entry.NameCn}」（{value}）在官方 1.0 Removed Items 清单中，请核对当前版本是否仍掉落（少数旧基底仍用于特定传奇，属于官方保留数据的冲突项）。", rule));
                            }

                            // 少量明确基底与 Class 不符时提醒；大量基底列表与窄 Class 白名单取交集是主流过滤器的常见写法，不刷屏。
                            if (entry.ClassEn.Length > 0 && classConditions.Count > 0 && totalExactBases is > 0 and <= 10
                                && !MatchesAnyClassCondition(classConditions, entry.ClassEn))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    $"「{entry.NameCn}」属于类别 {database.ChineseClassName(entry.ClassEn)}，与本规则中的类别不一致。", rule));
                            }
                        }

                        break;
                    }

                    case "CLASS":
                    {
                        foreach (var value in condition.Values)
                        {
                            if (FilterCatalog.RetiredClasses.TryGetValue(value, out var hint))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    $"类别「{value}」在 1.0 中已废弃：{hint}", rule));
                            }
                            else if (!IsKnownClassValue(database, value, condition.Op))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    $"类别「{value}」不在内置类别表中，可能是拼写错误或新版本新增类别。", rule));
                            }
                            else if (database.HasClass(value) && database.ChineseClassName(value) == value)
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Info,
                                    $"类别「{value}」暂无中文译名。", rule));
                            }
                        }

                        break;
                    }

                    case "RARITY":
                    {
                        foreach (var value in condition.Values)
                        {
                            if (!FilterCatalog.Rarities.Contains(value, StringComparer.OrdinalIgnoreCase))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning, $"稀有度「{value}」不是有效值。", rule));
                            }
                        }

                        break;
                    }

                    case "SOCKETS":
                    {
                        foreach (var value in condition.Values)
                        {
                            if (!int.TryParse(value, out _) && !IsSocketColorGroup(value))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    "Sockets 的值应为数字（例如 >= 3）或颜色组合（例如 >= 5GGG 或 \"R-G-B\"）。", rule));
                            }
                        }

                        break;
                    }

                    case "ITEMLEVEL":
                    case "DROPLEVEL":
                    case "AREALEVEL":
                    case "GEMLEVEL":
                    case "STACKSIZE":
                    case "QUALITY":
                    case "BASEARMOUR":
                    case "BASEEVASION":
                    case "BASEENERGYSHIELD":
                    case "WAYSTONETIER":
                    case "MAPTIER":
                    case "LINKEDSOCKETS":
                    case "UNIDENTIFIEDITEMTIER":
                    case "HEIGHT":
                    case "WIDTH":
                    {
                        if (!condition.Values.Any(v => int.TryParse(v, out _)))
                        {
                            issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                $"条件「{FilterCatalog.ChineseOfCondition(condition.Keyword)}」需要一个数字。", rule));
                        }

                        break;
                    }
                }
            }

            foreach (var action in rule.Actions)
            {
                if (!action.IsKnown)
                {
                    issues.Add(new ValidationIssue(IssueSeverity.Warning, $"未识别的动作「{action.Keyword}」，将原样保留。", rule));
                    continue;
                }

                if (action.IsColorAction)
                {
                    // 透明度参数可省略：背景官方缺省 240，边框与文字官方缺省 255。
                    if (action.Args.Count is < 3 or > 4 || action.Args.Any(a => !IsByte(a)))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error,
                            $"「{action.Definition!.ChineseName}」需要 3 个或 4 个 0-255 的数值（红 绿 蓝 [透明度]，背景缺省 240、边框/文字缺省 255）。", rule));
                    }
                }
                else if (action.Keyword.Equals("SetFontSize", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.Args.Count != 1 || !int.TryParse(action.Args[0], out var size) || size < 1 || size > 45)
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "字体大小必须是 1-45 之间的整数。", rule));
                    }
                }
                else if (action.Keyword.Equals("PlayEffect", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.Args.Count == 0
                        || (!FilterCatalog.IsNone(action.ArgAt(0))
                            && !FilterCatalog.EffectColors.Contains(action.Args[0], StringComparer.OrdinalIgnoreCase)))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "掉落光柱需要一个有效颜色（例如 Red）或官方关闭值 None。", rule));
                    }
                }
                else if (action.Keyword.Equals("MinimapIcon", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.ArgAt(0) == "-1")
                    {
                        // 官方 Disabled Value：MinimapIcon -1，单参数即可关闭图标。
                    }
                    else if (action.Args.Count < 3)
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "小地图图标需要三个参数：大小 颜色 形状（或用 -1 关闭）。", rule));
                    }
                    else
                    {
                        if (!FilterCatalog.IconSizes.Contains(action.Args[0]))
                        {
                            issues.Add(new ValidationIssue(IssueSeverity.Warning, "小地图图标大小只能是 0、1、2。", rule));
                        }

                        if (!FilterCatalog.IconColors.Contains(action.Args[1], StringComparer.OrdinalIgnoreCase))
                        {
                            issues.Add(new ValidationIssue(IssueSeverity.Warning, "小地图图标颜色无效。", rule));
                        }

                        if (!FilterCatalog.IconShapes.Contains(action.Args[2], StringComparer.OrdinalIgnoreCase))
                        {
                            issues.Add(new ValidationIssue(IssueSeverity.Warning, "小地图图标形状无效。", rule));
                        }
                    }
                }
                else if (action.IsSoundAction)
                {
                    if (action.Args.Count == 0 || string.IsNullOrWhiteSpace(action.Args[0]))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "自定义音效缺少文件路径（或使用 None 关闭）。", rule));
                        continue;
                    }

                    if (action.Args.Count > 1 && (!int.TryParse(action.Args[1], out var volume) || volume < 0 || volume > 300))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "音效音量需在 0-300 之间。", rule));
                    }

                    if (FilterCatalog.IsNone(action.ArgAt(0)))
                    {
                        continue;
                    }

                    // 官方支持分号分隔多个文件随机播放：逐个检查扩展名与存在性，None 已由上方短路。
                    var soundPaths = SoundService.SplitPaths(action.ArgAt(0));
                    var badExtensionPaths = soundPaths.Where(p => !SoundService.HasKnownExtension(p)).ToList();
                    if (badExtensionPaths.Count > 0)
                    {
                        var message = badExtensionPaths.Count == soundPaths.Length
                            ? "音效文件建议使用 .mp3 / .wav / .ogg 格式。"
                            : $"部分音效文件建议使用 .mp3 / .wav / .ogg 格式：{string.Join("；", badExtensionPaths)}";
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, message, rule));
                    }

                    var missingPaths = SoundService.FindMissingPaths(action.ArgAt(0), document.FilePath, soundRoot);
                    if (missingPaths.Count > 0)
                    {
                        var names = missingPaths.Count <= 3
                            ? string.Join("、", missingPaths)
                            : $"{string.Join("、", missingPaths.Take(3))} 等 {missingPaths.Count} 个文件";
                        issues.Add(new ValidationIssue(IssueSeverity.Info,
                            $"音效文件「{names}」在本地未找到（若音频在游戏目录内仍可用，请确认随过滤器一起分发/放置）。", rule));
                    }
                }
                else if (action.Keyword.Equals("PlayAlertSound", StringComparison.OrdinalIgnoreCase)
                    || action.Keyword.Equals("PlayAlertSoundPositional", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.Args.Count == 1 && FilterCatalog.IsNone(action.ArgAt(0)))
                    {
                        continue;
                    }

                    if (!int.TryParse(action.ArgAt(0), out var soundId) || soundId is < 1 or > 16)
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, $"内置提示音 {action.Keyword} 音效 ID 官方范围为 1~16（或用 None 关闭）。", rule));
                    }

                    if (action.Args.Count > 1 && (!int.TryParse(action.ArgAt(1), out var bVolume) || bVolume < 0 || bVolume > 300))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "内置提示音音量需在 0-300 之间。", rule));
                    }
                }
                else if (action.Keyword.Equals("DisableDropSound", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.Args.Count > 1 || (action.Args.Count == 1
                        && !action.Args[0].Equals("True", StringComparison.OrdinalIgnoreCase)
                        && !action.Args[0].Equals("False", StringComparison.OrdinalIgnoreCase)))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "DisableDropSound 只接受可选布尔值 True / False（省略等同 True）。", rule));
                    }
                }
            }
        }

        private static bool IsKnownClassValue(ItemDatabase database, string value, CompareOp op)
        {
            if (database.HasClass(value))
            {
                return true;
            }

            // Class 隐式值官方支持部分名称匹配（如 "Helmet" 命中 "Helmets"），能唯一或明确地匹配现有类别时不报错。
            return op != CompareOp.Equal
                && value.Length > 0
                && database.Classes.Any(c => c.En.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool MatchesAnyClassCondition(IEnumerable<FilterCondition> classConditions, string classEn)
        {
            foreach (var condition in classConditions)
            {
                foreach (var value in condition.Values)
                {
                    if (condition.Op == CompareOp.Equal
                        ? classEn.Equals(value, StringComparison.OrdinalIgnoreCase)
                        : classEn.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>支持官方 5GGG 这类“最小孔数+颜色”写法以及 R-G-B / 5GBD 等颜色组合；D 代表 Delve 孔色。</summary>
        private static bool IsSocketColorGroup(string value)
        {
            if (value.Length == 0 || value == "-")
            {
                return false;
            }

            var hasColor = false;
            foreach (var ch in value)
            {
                if (char.IsDigit(ch) || ch == '-')
                {
                    continue;
                }

                if (ch is 'r' or 'g' or 'b' or 'w' or 'a' or 'd' or 'R' or 'G' or 'B' or 'W' or 'A' or 'D')
                {
                    hasColor = true;
                    continue;
                }

                return false;
            }

            return hasColor;
        }

        private static bool IsByte(string value) => byte.TryParse(value, out _);
    }
}
