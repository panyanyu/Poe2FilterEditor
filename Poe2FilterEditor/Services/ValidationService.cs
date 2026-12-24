using System;
using System.Collections.Generic;
using System.Linq;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 过滤器语法与内容校验（宽容模式：只提示，不阻断保存）。
    /// </summary>
    public static class ValidationService
    {
        public static List<ValidationIssue> Validate(FilterDocument document, ItemDatabase database, string? soundRoot)
        {
            var issues = new List<ValidationIssue>();
            var signatures = new Dictionary<string, FilterRule>(StringComparer.Ordinal);

            foreach (var rule in document.Rules)
            {
                ValidateRule(rule, document, database, soundRoot, issues);

                var signature = rule.Signature();
                if (signatures.TryGetValue(signature, out var first))
                {
                    issues.Add(new ValidationIssue(IssueSeverity.Info,
                        $"与第 {first.LineNumber} 行的规则条件完全相同，可能被前面的规则完全覆盖。", rule));
                }
                else
                {
                    signatures[signature] = rule;
                }
            }

            // 未收录基底提示按英文名去重：同一条目可能在不同层级规则中出现几十次，不必刷几十条相同提示。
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
            if (rule.Conditions.Count == 0 && !rule.IsDisabled)
            {
                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                    "规则没有任何过滤条件，会命中所有掉落（通配规则），可能截胡下方其它规则的颜色/音效。若非刻意请补充条件或设为停用。", rule));
            }

            // 同一关键字 + 同一比较符重复出现时才提示（ItemLevel >= 50 / ItemLevel < 60 这类区间写法是合法的）
            var duplicateConditions = rule.Conditions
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

            foreach (var condition in rule.Conditions)
            {
                if (!condition.IsKnown)
                {
                    issues.Add(new ValidationIssue(IssueSeverity.Warning, $"未识别的条件「{condition.Keyword}」，将原样保留。", rule));
                }

                // == / >= 等比较符均为官方标准语法（== 为精确匹配，与隐式子串匹配不同），不做误报。

                switch (condition.Keyword.ToUpperInvariant())
                {
                    case "BASETYPE":
                    {
                        var classValues = GetClassValues(rule);
                        foreach (var value in condition.Values)
                        {
                            var entry = database.Lookup(value);
                            if (entry.IsUnknown)
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Info,
                                    $"物品名「{value}」不在内置国服映射表中，界面会显示英文原名。", rule));
                            }

                            if (entry.ClassEn.Length > 0 && classValues.Count > 0
                                && !classValues.Contains(entry.ClassEn, StringComparer.OrdinalIgnoreCase))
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
                            else if (!database.HasClass(value))
                            {
                                issues.Add(new ValidationIssue(IssueSeverity.Warning,
                                    $"类别「{value}」不在内置类别表中，可能是拼写错误或已被删除。", rule));
                            }
                            else if (database.ChineseClassName(value) == value)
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
                                    "Sockets 的值应为数字（例如 >= 3）或颜色组合（例如 \"R-G-B\"）。", rule));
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
                    if (action.Args.Count != 4 || action.Args.Any(a => !IsByte(a)))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error,
                            $"「{action.Definition!.ChineseName}」需要 4 个 0-255 的数值（红 绿 蓝 透明度）。", rule));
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
                    if (action.Args.Count == 0 || !FilterCatalog.EffectColors.Contains(action.Args[0], StringComparer.OrdinalIgnoreCase))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "掉落光柱需要一个有效颜色，例如 Red。", rule));
                    }
                }
                else if (action.Keyword.Equals("MinimapIcon", StringComparison.OrdinalIgnoreCase))
                {
                    if (action.Args.Count < 3)
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "小地图图标需要三个参数：大小 颜色 形状。", rule));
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
                        issues.Add(new ValidationIssue(IssueSeverity.Error, "自定义音效缺少文件路径。", rule));
                        continue;
                    }

                    if (action.Args.Count > 1 && (!int.TryParse(action.Args[1], out var volume) || volume < 0 || volume > 300))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "音效音量需在 0-300 之间。", rule));
                    }

                    if (!SoundService.HasKnownExtension(action.Args[0]))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "音效文件建议使用 .mp3 / .wav / .ogg 格式。", rule));
                    }

                    if (!SoundService.Exists(action.Args[0], document.FilePath, soundRoot))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Info,
                            $"音效文件「{action.Args[0]}」在本地未找到（若音频在游戏目录内仍可用，请确认随过滤器一起分发/放置）。", rule));
                    }
                }
                else if (action.Keyword.Equals("PlayAlertSound", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(action.ArgAt(0), out var soundId) || soundId <= 0)
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "内置提示音 PlayAlertSound 需要一个正整数音效 ID（如 1~16）。", rule));
                    }

                    if (action.Args.Count > 1 && (!int.TryParse(action.ArgAt(1), out var bVolume) || bVolume < 0 || bVolume > 300))
                    {
                        issues.Add(new ValidationIssue(IssueSeverity.Warning, "内置提示音音量需在 0-300 之间。", rule));
                    }
                }
            }
        }

        private static List<string> GetClassValues(FilterRule rule) =>
            rule.FindConditions("Class").SelectMany(c => c.Values).ToList();

        private static bool IsSocketColorGroup(string value) =>
            value.Length > 0 && value.All(ch =>
                ch == '-' || ch == 'r' || ch == 'g' || ch == 'b' || ch == 'w' || ch == 'a'
                || ch == 'R' || ch == 'G' || ch == 'B' || ch == 'W' || ch == 'A');

        private static bool IsByte(string value) => byte.TryParse(value, out _);
    }
}
