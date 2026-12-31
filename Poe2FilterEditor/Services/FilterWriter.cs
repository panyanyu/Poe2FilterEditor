using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// FilterDocument → 文本。未修改的规则原样输出；已修改的规则按 BodyEntries 原始相对顺序输出，
    /// 保留规则内注释、未知指令与空行的位置。
    /// </summary>
    public static class FilterWriter
    {
        private const string Indent = "    ";

        public static string Write(FilterDocument document, bool normalizeOperators = false)
        {
            var lines = new List<string>();

            foreach (var node in document.Nodes)
            {
                switch (node)
                {
                    case CommentNode comment:
                        lines.AddRange(comment.Lines);
                        break;
                    case BlankNode blank:
                        for (var i = 0; i < Math.Max(blank.Count, 1); i++)
                        {
                            lines.Add(string.Empty);
                        }

                        break;
                    case RawNode raw:
                        lines.Add(raw.Text);
                        break;
                    case FilterRule rule:
                        lines.AddRange(WriteRule(rule, normalizeOperators));
                        break;
                }
            }

            var sb = new StringBuilder();
            for (var i = 0; i < lines.Count; i++)
            {
                sb.Append(lines[i]);
                if (i < lines.Count - 1 || document.EndsWithNewLine)
                {
                    sb.Append(document.NewLine);
                }
            }

            return sb.ToString();
        }

        /// <summary>生成单条规则的文本行（不含停用注释前缀）。</summary>
        public static List<string> BuildRuleLines(FilterRule rule, bool normalizeOperators)
        {
            var header = rule.IsShow ? "Show" : "Hide";
            if (rule.HasHeaderComment || !string.IsNullOrWhiteSpace(rule.HeaderComment))
            {
                header = AppendComment(header, rule.HeaderComment, rule.HasHeaderComment || !string.IsNullOrWhiteSpace(rule.HeaderComment));
            }

            var lines = new List<string> { header };
            var emittedConditions = new HashSet<FilterCondition>();
            var emittedActions = new HashSet<FilterAction>();
            var emittedExtraCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var entry in rule.BodyEntries)
            {
                switch (entry.Kind)
                {
                    case FilterBodyEntryKind.Condition when entry.Condition != null && rule.Conditions.Contains(entry.Condition):
                        lines.Add(Indent + FormatCondition(entry.Condition, normalizeOperators));
                        emittedConditions.Add(entry.Condition);
                        break;
                    case FilterBodyEntryKind.Action when entry.Action != null && rule.Actions.Contains(entry.Action):
                        lines.Add(Indent + FormatAction(entry.Action));
                        emittedActions.Add(entry.Action);
                        break;
                    case FilterBodyEntryKind.Extra:
                        AppendExtraLine(lines, entry.Text);
                        emittedExtraCounts[entry.Text] = emittedExtraCounts.TryGetValue(entry.Text, out var count) ? count + 1 : 1;
                        break;
                }
            }

            // 兼容直接对 Conditions / Actions / ExtraLines 列表操作的调用方：补充尚未出现在 BodyEntries 的条目。
            foreach (var condition in rule.Conditions)
            {
                if (!emittedConditions.Contains(condition))
                {
                    lines.Add(Indent + FormatCondition(condition, normalizeOperators));
                }
            }

            foreach (var action in rule.Actions)
            {
                if (!emittedActions.Contains(action))
                {
                    lines.Add(Indent + FormatAction(action));
                }
            }

            foreach (var extra in rule.ExtraLines)
            {
                if (emittedExtraCounts.TryGetValue(extra, out var remaining) && remaining > 0)
                {
                    emittedExtraCounts[extra] = remaining - 1;
                    continue;
                }

                AppendExtraLine(lines, extra);
            }

            return lines;
        }

        private static void AppendExtraLine(List<string> lines, string extra)
        {
            if (extra.StartsWith(FilterParser.BlankBodyLinePrefix, StringComparison.Ordinal))
            {
                var suffix = extra.Substring(FilterParser.BlankBodyLinePrefix.Length);
                lines.Add(suffix.Length > 0 ? suffix : Indent);
                return;
            }

            lines.Add(Indent + extra);
        }

        public static string FormatCondition(FilterCondition condition, bool normalizeOperators)
        {
            // Class / BaseType 保持字符串加引号的规范写法；词缀文本（HasExplicitMod 等）首参数可能是词缀数量，
            // 数字不加引号；Sockets / SocketGroup 支持 5GGG 这类数字+颜色组合，不加引号，纯字母或带连字符组合加引号。
            var forceQuote = condition.Keyword.Equals("Class", StringComparison.OrdinalIgnoreCase)
                || condition.Keyword.Equals("BaseType", StringComparison.OrdinalIgnoreCase);
            var isCountedMod = condition.Keyword.Equals("HasExplicitMod", StringComparison.OrdinalIgnoreCase)
                || condition.Keyword.Equals("HasEnchantment", StringComparison.OrdinalIgnoreCase);
            var isSocketLike = condition.Keyword.Equals("Sockets", StringComparison.OrdinalIgnoreCase)
                || condition.Keyword.Equals("SocketGroup", StringComparison.OrdinalIgnoreCase);

            // == / >= 与隐式匹配（子串 / 等于）语义不同，任何情况下都不能删除比较符。
            // normalizeOperators 参数仅为兼容旧调用签名保留。
            var parts = new List<string> { condition.Keyword };
            if (condition.Op != CompareOp.Implicit)
            {
                parts.Add(condition.OpSymbol);
            }

            foreach (var value in condition.Values)
            {
                var quote = forceQuote
                    || (isCountedMod && !int.TryParse(value, out _))
                    || (isSocketLike && value.Length > 0 && (value.Contains('-') || value.All(char.IsLetter)));
                parts.Add(FilterLexer.FormatValue(value, quote));
            }

            var text = string.Join(" ", parts);
            return AppendComment(text, condition.InlineComment, condition.HasInlineComment || !string.IsNullOrWhiteSpace(condition.InlineComment));
        }

        public static string FormatAction(FilterAction action)
        {
            var parts = new List<string> { action.Keyword };

            for (var i = 0; i < action.Args.Count; i++)
            {
                var arg = action.Args[i];
                var quote = action.IsSoundAction && i == 0;
                parts.Add(FilterLexer.FormatValue(arg, quote));
            }

            var text = string.Join(" ", parts);
            return AppendComment(text, action.InlineComment, action.HasInlineComment || !string.IsNullOrWhiteSpace(action.InlineComment));
        }

        private static string AppendComment(string text, string? comment, bool hasComment)
        {
            if (!hasComment)
            {
                return text;
            }

            return string.IsNullOrWhiteSpace(comment) ? $"{text}    #" : $"{text}    # {comment}";
        }

        /// <summary>该规则最终写出的行（未修改时返回原始文本）。</summary>
        public static List<string> WriteRule(FilterRule rule, bool normalizeOperators)
        {
            if (!NeedsRegenerate(rule, normalizeOperators) && rule.OriginalLines.Count > 0)
            {
                return rule.OriginalLines;
            }

            var generated = BuildRuleLines(rule, normalizeOperators);
            if (rule.IsDisabled)
            {
                return generated.Select(line => line.Length == 0 ? "#" : "# " + line).ToList();
            }

            return generated;
        }

        public static bool NeedsRegenerate(FilterRule rule, bool normalizeOperators)
        {
            return rule.IsModified || rule.IsDisabled != rule.OriginallyDisabled;
        }

        /// <summary>按当前文档顺序刷新每个节点（含规则）的实际起始行号（1 起）。</summary>
        public static void UpdateLineNumbers(FilterDocument document, bool normalizeOperators = false)
        {
            var lineNumber = 1;
            foreach (var node in document.Nodes)
            {
                node.LineNumber = lineNumber;
                switch (node)
                {
                    case CommentNode comment:
                        lineNumber += comment.Lines.Count;
                        break;
                    case BlankNode blank:
                        lineNumber += Math.Max(blank.Count, 1);
                        break;
                    case RawNode:
                        lineNumber += 1;
                        break;
                    case FilterRule rule:
                        lineNumber += WriteRule(rule, normalizeOperators).Count;
                        break;
                }
            }
        }
    }
}
