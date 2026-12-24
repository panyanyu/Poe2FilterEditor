using System;
using System.IO;
using System.Linq;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.Tests
{
    public class FilterRoundTripTests
    {
        private static string SamplePath => Path.Combine(AppContext.BaseDirectory, "xx-0.4.filter");

        [Fact]
        public void 样例过滤器解析后原样写回()
        {
            var original = File.ReadAllText(SamplePath);
            var document = FilterParser.Parse(original, SamplePath);

            var written = FilterWriter.Write(document);

            Assert.Equal(original.Replace("\r\n", "\n"), written.Replace("\r\n", "\n"));
        }

        [Fact]
        public void 新版样例过滤器解析后原样写回()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "xx-1.0.filter");
            var original = File.ReadAllText(path);
            var document = FilterParser.Parse(original, path);

            Assert.True(document.RuleCount > 40, $"规则数偏少：{document.RuleCount}");
            Assert.Empty(document.Nodes.OfType<RawNode>());

            var written = FilterWriter.Write(document);

            Assert.Equal(original.Replace("\r\n", "\n"), written.Replace("\r\n", "\n"));
        }

        [Fact]
        public void 解析出全部规则且没有无法识别的顶层行()
        {
            var document = FilterParser.Parse(File.ReadAllText(SamplePath), SamplePath);

            Assert.True(document.RuleCount > 40, $"规则数偏少：{document.RuleCount}");
            Assert.Empty(document.Nodes.OfType<RawNode>());
        }

        [Fact]
        public void 规则内部条件与动作都被识别()
        {
            var document = FilterParser.Parse(File.ReadAllText(SamplePath), SamplePath);
            var divine = document.Rules.First(r => r.Conditions.Any(c =>
                c.Keyword == "BaseType" && c.Values.Contains("Divine Orb")));

            Assert.True(divine.IsShow);
            Assert.Equal("Currency", divine.FindCondition("Class")!.FirstValue);
            Assert.Equal(CompareOp.Equal, divine.FindCondition("BaseType")!.Op);
            Assert.Equal("Divine Orb", divine.FindCondition("BaseType")!.FirstValue);

            var border = divine.GetAction("SetBorderColor");
            Assert.NotNull(border);
            Assert.Equal(new[] { "255", "120", "0", "255" }, border!.Args);

            var sound = divine.GetAction("CustomAlertSound");
            Assert.NotNull(sound);
            Assert.Equal("sounds/神圣石.mp3", sound!.Args[0]);
            Assert.Equal("300", sound.Args[1]);

            Assert.Equal("金边", border.InlineComment);
            Assert.Empty(divine.ExtraLines);
        }

        [Fact]
        public void 多值类别条件可以正确拆分()
        {
            var document = FilterParser.Parse(File.ReadAllText(SamplePath), SamplePath);
            var rule = document.Rules.First(r =>
                r.FindCondition("Class")?.Values.Count == 7 && r.FindCondition("Class")!.Values.Contains("Crossbows"));

            Assert.Contains("One Hand Axes", rule.FindCondition("Class")!.Values);
        }

        [Fact]
        public void 修改规则后仍保留无法识别的条件()
        {
            const string text = "Show\n    Class \"Currency\"\n    HasExplicitMod \"foo\" \"bar\"\n    SetTextColor 1 2 3 4\n";
            var document = FilterParser.Parse(text, null);
            var rule = document.Rules.Single();

            rule.IsShow = false;
            rule.MarkModified();

            var written = FilterWriter.Write(document);

            Assert.Contains("Hide", written);
            Assert.Contains("HasExplicitMod \"foo\" \"bar\"", written);
            Assert.Contains("SetTextColor 1 2 3 4", written);
        }

        [Fact]
        public void 写出时始终保留比较符避免改变匹配语义()
        {
            const string text = "Show\n    Class == \"Currency\"\n    BaseType >= \"Divine Orb\"\n";
            var document = FilterParser.Parse(text, null);

            // 即使传入旧的兼容参数 true，也不能删除有语义差异的比较符
            var written = FilterWriter.Write(document, normalizeOperators: true);

            Assert.Contains("==", written);
            Assert.Contains(">=", written);
            Assert.False(FilterWriter.NeedsRegenerate(document.Rules.First(), true));
        }

        [Fact]
        public void 单等号比较符可解析为精确比较而不污染数值()
        {
            const string text = "Show\n    ItemLevel = 80\n";
            var rule = FilterParser.Parse(text, null).Rules.Single();

            Assert.Equal(CompareOp.Equal, rule.FindCondition("ItemLevel")!.Op);
            Assert.Equal("80", rule.FindCondition("ItemLevel")!.FirstValue);
            Assert.Contains("80", rule.FindCondition("ItemLevel")!.Values);
        }

        [Fact]
        public void 停用规则写回为整块注释()
        {
            const string text = "Show\n    Class \"Currency\"\n    SetFontSize 45\n";
            var document = FilterParser.Parse(text, null);
            var rule = document.Rules.Single();

            rule.IsDisabled = true;
            var written = FilterWriter.Write(document);
            var lines = written.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            Assert.All(lines, line => Assert.StartsWith("#", line));

            var reparsed = FilterParser.Parse(written, null);
            Assert.Single(reparsed.Rules);
            Assert.True(reparsed.Rules.Single().IsDisabled);
            Assert.Equal("Currency", reparsed.Rules.Single().FindCondition("Class")!.FirstValue);
        }

        [Fact]
        public void 以Show开头的说明注释不会被当成规则也不丢字()
        {
            const string text = "# Show 普通物品（示例）\n# 这段是说明文字\n\nShow\n    Class \"Currency\"\n";
            var document = FilterParser.Parse(text, null);

            Assert.Single(document.Rules);

            var comment = Assert.Single(document.Nodes.OfType<CommentNode>());
            Assert.Contains("Show 普通物品（示例）", comment.Lines[0]);

            var written = FilterWriter.Write(document);
            Assert.Equal(text.Replace("\r\n", "\n"), written.Replace("\r\n", "\n"));
            Assert.Contains("普通物品（示例）", written);
        }

        [Fact]
        public void 文件中已注释掉的规则可识别且原样写回()
        {
            const string text = "# Show\n#   Class \"Currency\"\n#   SetFontSize 45\n";
            var document = FilterParser.Parse(text, null);

            var rule = Assert.Single(document.Rules);
            Assert.True(rule.IsDisabled);
            Assert.Equal("Currency", rule.FindCondition("Class")!.FirstValue);

            var written = FilterWriter.Write(document);
            Assert.Equal(text.Replace("\r\n", "\n"), written.Replace("\r\n", "\n"));
        }

        [Fact]
        public void 保存时不会重排文件中已有的停用规则()
        {
            // 原文件用的是 3 空格缩进 + 行尾注释，未被编辑时应逐字保留
            const string text = "# Hide\n#   Class \"Currency\"   # 停用说明\n";
            var document = FilterParser.Parse(text, null);

            Assert.True(FilterWriter.NeedsRegenerate(document.Rules.Single(), false) == false);
            Assert.Equal(text, FilterWriter.Write(document));
        }

        [Fact]
        public void 规则体内的缩进注释不会截断规则()
        {
            const string text = "Show\n    Class \"Currency\"\n    # 这是规则内的说明\n    BaseType \"Divine Orb\"\n    SetFontSize 45\n";
            var document = FilterParser.Parse(text, null);

            var rule = Assert.Single(document.Rules);
            Assert.Equal("Currency", rule.FindCondition("Class")!.FirstValue);
            Assert.Equal("Divine Orb", rule.FindCondition("BaseType")!.FirstValue);
            Assert.Equal("45", rule.GetAction("SetFontSize")!.ArgAt(0));
            Assert.Contains(rule.ExtraLines, l => l.Contains("这是规则内的说明"));

            Assert.Equal(text.Replace("\r\n", "\n"), FilterWriter.Write(document).Replace("\r\n", "\n"));
        }

        [Fact]
        public void 空行与行尾换行保持稳定()
        {
            const string text = "Show\n    Class \"Currency\"\n\n\nHide\n    Class \"Belts\"\n";
            var document = FilterParser.Parse(text, null);

            Assert.True(document.EndsWithNewLine);
            Assert.Equal(text.Replace("\r\n", "\n"), FilterWriter.Write(document).Replace("\r\n", "\n"));
        }

        [Fact]
        public void 无法识别的行降级为原始行不丢失()
        {
            const string text = "Show\n    Class \"Currency\"\n    SomeUnknownDirective 1 2 3\n";
            var document = FilterParser.Parse(text, null);
            var rule = document.Rules.Single();

            Assert.Contains("SomeUnknownDirective 1 2 3", rule.ExtraLines);
            Assert.Contains("SomeUnknownDirective 1 2 3", FilterWriter.Write(document));
        }

        [Fact]
        public void 保存后重新载入修改仍然存在且生成备份()
        {
            var temp = Path.Combine(Path.GetTempPath(), "poe2-save-" + Guid.NewGuid().ToString("N") + ".filter");
            File.Copy(SamplePath, temp, true);

            try
            {
                var document = FilterFileService.Load(temp);
                var rule = document.Rules.First(r => r.Conditions.Any(c =>
                    c.Keyword == "BaseType" && c.Values.Contains("Divine Orb")));

                rule.SetConditionValue("Rarity", "Unique");
                FilterFileService.Save(document, temp);

                var reloaded = FilterFileService.Load(temp);
                var reloadedRule = reloaded.Rules.First(r => r.Conditions.Any(c => c.Values.Contains("Divine Orb")));

                Assert.Equal("Unique", reloadedRule.FindCondition("Rarity")!.FirstValue);
                Assert.Equal(document.RuleCount, reloaded.RuleCount);
                Assert.True(File.Exists(temp + ".bak"));
                Assert.False(document.IsDirty);
                Assert.False(reloadedRule.IsModified);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }

                if (File.Exists(temp + ".bak"))
                {
                    File.Delete(temp + ".bak");
                }
            }
        }

        [Fact]
        public void 颜色解析与格式化()
        {
            Assert.True(FilterColor.TryParse("255 120 0 255", out var color));
            Assert.Equal((byte)255, color.R);
            Assert.Equal((byte)120, color.G);
            Assert.Equal((byte)0, color.B);
            Assert.Equal("#FF7800", color.ToHexText());
            Assert.Equal("255 120 0 255", color.ToRgbText());
        }

        [Fact]
        public void 停用规则后紧跟普通注释时不会重复消费注释()
        {
            const string text = "# Show\n#   Class \"Currency\"\n# 分隔注释\n";
            var document = FilterParser.Parse(text, null);

            var rule = Assert.Single(document.Rules);
            Assert.True(rule.IsDisabled);
            Assert.Equal("Currency", rule.FindCondition("Class")!.FirstValue);

            var comment = Assert.Single(document.Nodes.OfType<CommentNode>());
            Assert.Equal("# 分隔注释", comment.Lines.Single());
            Assert.Equal(text, FilterWriter.Write(document));
        }

        [Fact]
        public void 只有标题注释没有规则体时不会被误判为停用规则()
        {
            const string text = "# Show\n# really a comment\n";
            var document = FilterParser.Parse(text, null);

            Assert.Empty(document.Rules);
            var comment = Assert.Single(document.Nodes.OfType<CommentNode>());
            Assert.Equal(2, comment.Lines.Count);
            Assert.Equal(text, FilterWriter.Write(document));
        }

        [Fact]
        public void 装饰性注释开头的块不会被当成停用规则体()
        {
            const string text = "# Hide\n# ---- 说明 ----\n#     Class \"Currency\"\n";
            var document = FilterParser.Parse(text, null);

            Assert.Empty(document.Rules);
            Assert.Equal(text, FilterWriter.Write(document));
        }

        [Fact]
        public void 停用规则的行号对应文件实际行号()
        {
            const string text = "Show\n    Class \"Currency\"\n\n# Show\n#   Class \"Stackable Currency\"\n";
            var document = FilterParser.Parse(text, null);

            var rule = document.Rules.Single(r => r.IsDisabled);
            Assert.Equal(4, rule.LineNumber);
        }

        [Fact]
        public void 规则体后的缩进空白行不会吃掉下一条条件()
        {
            // 第 3 行是 4 个空格（无其他内容），以前的实现会把规则截断在这里
            const string text = "Show\n    Class \"Stackable Currency\"\n    \n    BaseType \"Divine Orb\"\n";
            var document = FilterParser.Parse(text, null);

            var rule = Assert.Single(document.Rules);
            Assert.Equal("Divine Orb", rule.FindCondition("BaseType")?.FirstValue);
            Assert.Equal(text, FilterWriter.Write(document));

            rule.IsShow = false;
            rule.MarkModified();
            Assert.Contains("BaseType \"Divine Orb\"", FilterWriter.Write(document));
        }

        [Fact]
        public void 规则头行尾注释在修改后仍保留()
        {
            const string text = "Show # 说明\n    Class \"Currency\"\n";
            var document = FilterParser.Parse(text, null);
            var rule = document.Rules.Single();
            Assert.Equal("说明", rule.HeaderComment);

            rule.IsShow = false;
            rule.MarkModified();
            var written = FilterWriter.Write(document);
            Assert.Contains("Hide    # 说明", written);
        }
    }
}
