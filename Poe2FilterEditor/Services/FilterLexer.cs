using System.Collections.Generic;
using System.Text;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 引号感知的过滤器行分词器。支持 <c>"Two Hand Swords"</c> 这类带空格的值、转义引号与行尾 <c>#</c> 注释。
    /// </summary>
    public static class FilterLexer
    {
        public static (List<string> Tokens, string? InlineComment) Tokenize(string line) =>
            TokenizeDetailed(line) is var result ? (result.Tokens, result.Comment) : default;

        public static (List<string> Tokens, string? Comment, bool HasComment) TokenizeDetailed(string line)
        {
            var tokens = new List<string>();
            string? comment = null;
            var hasComment = false;
            var builder = new StringBuilder();
            var inQuotes = false;
            var hasToken = false;

            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];

                if (inQuotes)
                {
                    if (ch == '\\')
                    {
                        var run = 0;
                        while (i + run < line.Length && line[i + run] == '\\')
                        {
                            run++;
                        }

                        var next = i + run;
                        if (next < line.Length && line[next] == '"')
                        {
                            // 紧邻引号的一串反斜杠：偶数个表示一半字面反斜杠并结束引号，奇数个表示一半反斜杠加一个转义引号。
                            builder.Append('\\', run / 2);
                            if (run % 2 == 1)
                            {
                                builder.Append('"');
                                i = next;
                            }
                            else
                            {
                                i = next - 1;
                            }
                        }
                        else
                        {
                            builder.Append('\\', run);
                            i = next - 1;
                        }

                        hasToken = true;
                        continue;
                    }

                    if (ch == '"')
                    {
                        inQuotes = false;
                        continue;
                    }

                    builder.Append(ch);
                    continue;
                }

                if (ch == '"')
                {
                    inQuotes = true;
                    hasToken = true;
                    continue;
                }

                if (ch == '#')
                {
                    hasComment = true;
                    comment = line.Substring(i + 1).Trim();
                    break;
                }

                if (char.IsWhiteSpace(ch))
                {
                    if (hasToken || builder.Length > 0)
                    {
                        tokens.Add(builder.ToString());
                        builder.Clear();
                        hasToken = false;
                    }

                    continue;
                }

                builder.Append(ch);
                hasToken = true;
            }

            if (builder.Length > 0 || hasToken)
            {
                tokens.Add(builder.ToString());
            }

            return (tokens, comment, hasComment);
        }

        /// <summary>需要加引号的值：包含空白、# 或引号、为空，或以反斜杠结尾。</summary>
        public static bool NeedsQuotes(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return true;
            }

            foreach (var ch in value)
            {
                if (char.IsWhiteSpace(ch) || ch == '#' || ch == '"')
                {
                    return true;
                }
            }

            return value.EndsWith("\\", System.StringComparison.Ordinal);
        }

        /// <summary>输出带引号的字符串：转义内部引号，并保证收尾前反斜杠配对成偶数（词法器按偶数对解析）。</summary>
        public static string Quote(string value)
        {
            var sb = new StringBuilder("\"");
            for (var i = 0; i < value.Length;)
            {
                var ch = value[i];
                if (ch == '\\')
                {
                    var end = i;
                    while (end < value.Length && value[end] == '\\')
                    {
                        end++;
                    }

                    var run = end - i;
                    if (end < value.Length && value[end] == '"')
                    {
                        sb.Append('\\', run * 2 + 1).Append('"');
                    }
                    else if (end == value.Length)
                    {
                        sb.Append('\\', run * 2);
                    }
                    else
                    {
                        sb.Append('\\', run);
                    }

                    i = end;
                    continue;
                }

                if (ch == '"')
                {
                    sb.Append("\\\"");
                }
                else
                {
                    sb.Append(ch);
                }

                i++;
            }

            return sb.Append('"').ToString();
        }

        public static string FormatValue(string value, bool forceQuote)
        {
            if (forceQuote || NeedsQuotes(value))
            {
                return Quote(value);
            }

            return value;
        }
    }
}
