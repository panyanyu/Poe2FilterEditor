using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 文本 → FilterDocument。解析过程绝不抛异常，无法识别的内容降级为 RawNode / ExtraLines 原样保留。
    /// </summary>
    public static class FilterParser
    {
        private static readonly Regex RuleHeader = new(@"^(Show|Hide)(?=\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly string[] Operators = { "==", "=", "!=", "!", ">=", "<=", ">", "<" };

        /// <summary>规则体内只含空白字符的行用该前缀标记，写回时原样还原为空白行。</summary>
        public const string BlankBodyLinePrefix = "//blank:";

        public static FilterDocument Parse(string text, string? filePath = null)
        {
            var document = new FilterDocument
            {
                FilePath = filePath,
                NewLine = text.Contains("\r\n") ? "\r\n" : "\n"
            };

            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            var raw = normalized.Split('\n').ToList();
            document.EndsWithNewLine = raw.Count > 0 && raw[^1].Length == 0;
            if (document.EndsWithNewLine)
            {
                raw.RemoveAt(raw.Count - 1);
            }

            var index = 0;
            while (index < raw.Count)
            {
                var line = raw[index];
                var trimmed = line.Trim();

                if (trimmed.Length == 0)
                {
                    var blankStart = index;
                    while (index < raw.Count && raw[index].Trim().Length == 0)
                    {
                        index++;
                    }

                    document.Nodes.Add(new BlankNode
                    {
                        LineNumber = blankStart + 1,
                        Count = index - blankStart
                    });
                    continue;
                }

                if (trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    index = ParseCommentBlock(raw, index, document);
                    continue;
                }

                var header = RuleHeader.Match(trimmed);
                if (header.Success)
                {
                    index = ParseRule(raw, index, header.Groups[1].Value, document);
                    continue;
                }

                document.Nodes.Add(new RawNode(line) { LineNumber = index + 1 });
                index++;
            }

            return document;
        }

        private static int ParseCommentBlock(List<string> raw, int start, FilterDocument document)
        {
            var end = start;
            while (end < raw.Count && raw[end].TrimStart().StartsWith("#", StringComparison.Ordinal))
            {
                end++;
            }

            var block = raw.GetRange(start, end - start);

            // 连续 # 行里可能前面是普通标题注释（如「# 新建规则草稿」），紧接着一条停用的 # Show 规则。
            // 从每个 # Show / # Hide 候选偏移处尝试切分：前半段作为 CommentNode，后半段作为停用规则，全部原行都保留。
            for (var offset = 0; offset < block.Count; offset++)
            {
                var sub = block.GetRange(offset, block.Count - offset);
                var candidate = TryParseDisabledRule(sub, start + offset + 1);
                if (candidate == null)
                {
                    continue;
                }

                if (offset > 0)
                {
                    var prefixComment = new CommentNode { LineNumber = start + 1 };
                    prefixComment.Lines.AddRange(block.GetRange(0, offset));
                    document.Nodes.Add(prefixComment);
                }

                document.Nodes.Add(candidate);
                return start + offset + candidate.OriginalLines.Count;
            }

            var comment = new CommentNode { LineNumber = start + 1 };
            comment.Lines.AddRange(block);
            document.Nodes.Add(comment);
            return end;
        }

        /// <summary>
        /// 尝试把连续注释行解析成一条停用规则；只消费到第一个不属于规则体的行，
        /// 返回 null 表示这块注释不是停用规则（普通说明注释）。
        /// </summary>
        private static FilterRule? TryParseDisabledRule(List<string> block, int lineNumber)
        {
            if (block.Count < 2)
            {
                return null;
            }

            var firstUncommented = Uncomment(block[0]).Trim();
            var header = RuleHeader.Match(firstUncommented);
            var headerTail = header.Success ? firstUncommented.Substring(header.Length).TrimStart() : string.Empty;
            if (!header.Success || (headerTail.Length > 0 && !headerTail.StartsWith("#", StringComparison.Ordinal)))
            {
                return null;
            }

            var headerTokens = FilterLexer.TokenizeDetailed(firstUncommented);
            var rule = new FilterRule
            {
                LineNumber = lineNumber,
                IsShow = !header.Groups[1].Value.Equals("Hide", StringComparison.OrdinalIgnoreCase),
                IsDisabled = true,
                OriginallyDisabled = true,
                HeaderComment = headerTokens.Comment,
                HasHeaderComment = headerTokens.HasComment
            };
            rule.OriginalLines.Add(block[0]);

            var consumed = 1;
            for (var i = 1; i < block.Count; i++)
            {
                var inner = Uncomment(block[i]);
                if (inner.Length == 0)
                {
                    // 「#」后什么都没写：属于说明注释的分隔，不视为停用规则的规则体
                    break;
                }

                if (!char.IsWhiteSpace(inner[0]))
                {
                    // 顶格的 # 行属于说明注释，不属于停用规则
                    break;
                }

                if (inner.Trim().Length == 0)
                {
                    // 「#」后只有空白：空注释行只在其后仍紧跟规则体时才留在规则里
                    var nextIsBody = i + 1 < block.Count
                        && Uncomment(block[i + 1]).Trim().Length > 0
                        && Uncomment(block[i + 1])[0] != '#'
                        && char.IsWhiteSpace(Uncomment(block[i + 1])[0])
                        && IsBodyLine(Uncomment(block[i + 1]));
                    if (!nextIsBody)
                    {
                        break;
                    }

                    AddParsedExtra(rule, BlankBodyLinePrefix);
                    consumed++;
                    continue;
                }

                if (!IsBodyLine(inner))
                {
                    // 形如「# ---- 说明 ----」的装饰注释不是指令，停止消费，留给后续普通注释
                    break;
                }

                ParseBodyLine(rule, inner.Trim());
                consumed++;
            }

            if (consumed == 1)
            {
                // 只有 # Show 这一行，没有规则体：当作普通注释处理
                return null;
            }

            rule.OriginalLines.AddRange(block.GetRange(1, consumed - 1));
            rule.IsModified = false;
            return rule;
        }

        /// <summary>判断一行（已去掉 # 前缀）是否像规则体内容：指令/条件/注释/无法识别的「关键字 值」行。</summary>
        private static bool IsBodyLine(string inner)
        {
            var trimmed = inner.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                return true;
            }

            var (tokens, _) = FilterLexer.Tokenize(trimmed);
            if (tokens.Count == 0)
            {
                return true;
            }

            var keyword = tokens[0];
            if (FilterCatalog.IsCondition(keyword) || FilterCatalog.IsAction(keyword))
            {
                return true;
            }

            // 无法识别的指令：要求第一个词是像关键字的标识符（字母/下划线开头），
            // 这样「---- 说明 ----」这类纯装饰注释不会被误当成停用规则的规则体。
            return char.IsLetter(keyword[0]) || keyword[0] == '_';
        }

        private static int ParseRule(List<string> raw, int start, string showHide, FilterDocument document)
        {
            var body = new List<string>();
            var end = start + 1;
            while (end < raw.Count)
            {
                var line = raw[end];
                if (line.Trim().Length == 0)
                {
                    // 空行结束规则；连续空白行由外层统一解析为 BlankNode。
                    // 只含空白的「缩进行」如果后面紧跟缩进的规则体内容（例如复制粘贴留下的行），
                    // 把它当作规则体里的占位空白保留，否则后续条件会被截断成无法识别的原始行。
                    if (line.Length > 0 && char.IsWhiteSpace(line[0]) && NextNonBlankIsBody(raw, end + 1))
                    {
                        body.Add(line);
                        end++;
                        continue;
                    }

                    break;
                }

                if (line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    // 缩进注释属于规则体（例如规则内的分段说明），不能截断规则；
                    // 顶格的注释才是下一条规则的标题/分组。
                    if (char.IsWhiteSpace(line[0]))
                    {
                        body.Add(line);
                        end++;
                        continue;
                    }

                    break;
                }

                if (!char.IsWhiteSpace(line[0]))
                {
                    break;
                }

                body.Add(line);
                end++;
            }

            var headerTokens = FilterLexer.TokenizeDetailed(raw[start]);
            var rule = new FilterRule
            {
                LineNumber = start + 1,
                IsShow = !showHide.Equals("Hide", StringComparison.OrdinalIgnoreCase),
                HeaderComment = headerTokens.Comment,
                HasHeaderComment = headerTokens.HasComment
            };
            rule.OriginalLines.Add(raw[start]);
            rule.OriginalLines.AddRange(body);
            foreach (var line in body)
            {
                if (line.Trim().Length == 0)
                {
                    AddParsedExtra(rule, BlankBodyLinePrefix + line);
                    continue;
                }

                ParseBodyLine(rule, line.Trim());
            }

            document.Nodes.Add(rule);
            return end;
        }

        /// <summary>跳过空行后，下一行是否是缩进的规则体内容（不是新规则 / 顶格注释 / 文件结尾）。</summary>
        private static bool NextNonBlankIsBody(List<string> raw, int from)
        {
            var i = from;
            while (i < raw.Count && raw[i].Trim().Length == 0)
            {
                i++;
            }

            if (i >= raw.Count)
            {
                return false;
            }

            var line = raw[i];
            if (!char.IsWhiteSpace(line[0]))
            {
                return false;
            }

            var trimmed = line.TrimStart();
            return !trimmed.StartsWith("#", StringComparison.Ordinal);
        }

        private static string Uncomment(string line)
        {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                return line;
            }

            trimmed = trimmed.Substring(1);
            if (trimmed.StartsWith(" ", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(1);
            }

            return trimmed;
        }

        private static void AddParsedExtra(FilterRule rule, string text)
        {
            rule.ExtraLines.Add(text);
            rule.BodyEntries.Add(FilterBodyEntry.ForExtra(text));
        }

        private static void ParseBodyLine(FilterRule rule, string content)
        {
            if (content.Length == 0)
            {
                return;
            }

            var (tokens, comment, hasComment) = FilterLexer.TokenizeDetailed(content);
            if (tokens.Count == 0)
            {
                // 保留整行注释原文（含单独的 # 空注释行与内部空格），写回时按原位输出。
                AddParsedExtra(rule, content);
                return;
            }

            var keyword = tokens[0];
            var rest = tokens.Skip(1).ToList();
            var op = CompareOp.Implicit;

            // 已知条件支持关键字与算符无空格连写（如 ItemLevel>=65、BaseType=="Divine Orb"）。
            // 仅当关键字后紧跟算符起始字符时才拆，避免误拆未收录指令名或普通值。
            if (!FilterCatalog.IsCondition(keyword) && !FilterCatalog.IsAction(keyword))
            {
                var attachedKeyword = FilterCatalog.Conditions
                    .Select(c => c.Keyword)
                    .OrderByDescending(k => k.Length)
                    .FirstOrDefault(k => keyword.Length > k.Length
                        && keyword.StartsWith(k, StringComparison.OrdinalIgnoreCase)
                        && keyword[k.Length] is '=' or '!' or '>' or '<');
                if (attachedKeyword != null)
                {
                    rest.Insert(0, keyword.Substring(attachedKeyword.Length));
                    keyword = attachedKeyword;
                }
            }

            // 只有条件才有比较符；动作首参数（如文件名 !=tag.mp3 或 a=b.mp3）绝不能按比较符拆分。
            if (FilterCatalog.IsCondition(keyword) && rest.Count > 0)
            {
                if (Operators.Contains(rest[0]))
                {
                    op = FilterCondition.ParseOp(rest[0]);
                    rest = rest.Skip(1).ToList();
                }
                else if (TrySplitAttachedOperator(rest[0], out var opToken, out var remainder))
                {
                    // 官方写法如 HasExplicitMod >=2 "of Haast"：算符与数字紧连在同一个 token 中。
                    op = FilterCondition.ParseOp(opToken);
                    rest = rest.Skip(1).ToList();
                    if (remainder.Length > 0)
                    {
                        rest.Insert(0, remainder);
                    }
                }
            }

            if (FilterCatalog.IsCondition(keyword))
            {
                var condition = new FilterCondition(keyword, op)
                {
                    InlineComment = comment,
                    HasInlineComment = hasComment
                };
                condition.Values.AddRange(rest);
                rule.Conditions.Add(condition);
                rule.BodyEntries.Add(FilterBodyEntry.ForCondition(condition));
                return;
            }

            if (FilterCatalog.IsAction(keyword))
            {
                var action = new FilterAction(keyword)
                {
                    InlineComment = comment,
                    HasInlineComment = hasComment
                };
                action.Args.AddRange(rest);
                rule.Actions.Add(action);
                rule.BodyEntries.Add(FilterBodyEntry.ForAction(action));
                return;
            }

            // 未收录的新版指令作为原始行原样保留（位置由 BodyEntries 固定），由校验/搜索/签名统一识别。
            AddParsedExtra(rule, content);
        }

        private static readonly string[] OperatorPrefixes =
        {
            "==", "!=", ">=", "<=", "=", "!", ">", "<"
        };

        private static bool TrySplitAttachedOperator(string token, out string opToken, out string remainder)
        {
            foreach (var candidate in OperatorPrefixes)
            {
                if (token.Length > candidate.Length && token.StartsWith(candidate, StringComparison.Ordinal))
                {
                    opToken = candidate;
                    remainder = token.Substring(candidate.Length);
                    return true;
                }
            }

            opToken = string.Empty;
            remainder = string.Empty;
            return false;
        }
    }
}
