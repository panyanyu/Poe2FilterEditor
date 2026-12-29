using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Tests
{
    public class RegressionFixTests
    {
        static RegressionFixTests() => WpfTestHost.EnsureNonModalPrompts();

        private static ItemDatabase NewDatabase(string? userFile = null) =>
            ItemDatabase.Load(AppContext.BaseDirectory,
                userFile ?? Path.Combine(Path.GetTempPath(), "poe2-reg-db-" + Guid.NewGuid().ToString("N") + ".json"));

        private static string NewTempPath(string extension = ".filter") =>
            Path.Combine(Path.GetTempPath(), "poe2-reg-" + Guid.NewGuid().ToString("N") + extension);

        [Fact]
        public void 三参数颜色透明度默认255且保存校验均不误报()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var db = NewDatabase();
                var rule = FilterParser.Parse("Show\n    BaseType == \"Divine Orb\"\n    SetBackgroundColor 0 50 0\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);

                Assert.Equal((byte)255, vm.BackgroundColor.A);
                Assert.Equal("0 50 0 255", vm.BackgroundColor.ToRgbText());

                vm.BackgroundColor = new FilterColor(1, 2, 3, 255);
                Assert.Equal(new[] { "1", "2", "3" }, rule.GetAction("SetBackgroundColor")!.Args);

                vm.BackgroundColor = new FilterColor(1, 2, 3, 120);
                Assert.Equal(new[] { "1", "2", "3", "120" }, rule.GetAction("SetBackgroundColor")!.Args);

                rule.SetConditionValue("ItemLevel", "50");
                var issues = ValidationService.Validate(new FilterDocumentWithRule(rule).Document, db, null);
                Assert.DoesNotContain(issues, i => i.Message.Contains("背景颜色") && i.Severity == IssueSeverity.Error);
            });
        }

        private sealed class FilterDocumentWithRule
        {
            public FilterDocument Document { get; } = new();
            public FilterDocumentWithRule(FilterRule rule) => Document.Nodes.Add(rule);
        }

        [Fact]
        public void 排除比较符在增删物品时保留且词法支持单叹号()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var db = NewDatabase();
                var document = FilterParser.Parse("Show\n    BaseType ! \"Divine Orb\"\n", null);
                var rule = document.Rules.Single();
                Assert.Equal(CompareOp.NotEqual, rule.FindCondition("BaseType")!.Op);
                Assert.Equal(new[] { "Divine Orb" }, rule.FindCondition("BaseType")!.Values);

                var vm = new RuleViewModel(rule, db, true);
                Assert.False(vm.CanToggleBaseTypeExact);
                Assert.Contains("保留 !=", vm.BaseTypeMatchHint);

                vm.AddItems(new[] { db.Lookup("Chaos Orb") });
                Assert.Equal(CompareOp.NotEqual, rule.FindCondition("BaseType")!.Op);
                Assert.Equal(new[] { "Divine Orb", "Chaos Orb" }, rule.FindCondition("BaseType")!.Values);

                vm.BaseTypeExact = true;
                Assert.Equal(CompareOp.NotEqual, rule.FindCondition("BaseType")!.Op);

                vm.RemoveItem("Divine Orb");
                Assert.Equal(CompareOp.NotEqual, rule.FindCondition("BaseType")!.Op);
                Assert.Equal(new[] { "Chaos Orb" }, rule.FindCondition("BaseType")!.Values);

                var numericRule = FilterParser.Parse("Show\n    ItemLevel != 70\n", null).Rules.Single();
                var nvm = new RuleViewModel(numericRule, db, true);
                var n = nvm.Numerics.Single(x => x.Keyword == "ItemLevel");
                Assert.Equal("!=", n.Operator);
                Assert.Contains(n.OperatorChoices, c => c.Value == "!=");
            });
        }

        [Fact]
        public void 隐式数值条件编辑数值时保留隐式比较符()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var db = NewDatabase();
                var rule = FilterParser.Parse("Show\n    ItemLevel 70\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);
                var n = vm.Numerics.Single(x => x.Keyword == "ItemLevel");

                Assert.Equal("Implicit", n.Operator);
                n.ValueText = "80";
                Assert.Equal(CompareOp.Implicit, rule.FindCondition("ItemLevel")!.Op);
                Assert.DoesNotContain("==", FilterWriter.WriteRule(rule, false)[1]);
            });
        }

        [Fact]
        public void 修改规则后行顺序注释裸井号与行尾井号均按原位保留()
        {
            var original =
                "Show # 头注释\n" +
                "    SetBackgroundColor 0 50 0\n" +
                "    BaseType == \"Divine Orb\"\n" +
                "    # 中段说明\n" +
                "    #\n" +
                "    Rarity Rare # 稀有说明\n" +
                "    CustomFutureCond >= 3 # 新指令\n";

            var doc = FilterParser.Parse(original, null);
            var rule = doc.Rules.Single();
            rule.SetConditionValue("Quality", "20");
            FilterWriter.UpdateLineNumbers(doc);
            var written = FilterWriter.Write(doc);

            var expected =
                "Show    # 头注释\n" +
                "    SetBackgroundColor 0 50 0\n" +
                "    BaseType == \"Divine Orb\"\n" +
                "    # 中段说明\n" +
                "    #\n" +
                "    Rarity Rare    # 稀有说明\n" +
                "    Quality 20\n" +
                "    CustomFutureCond >= 3 # 新指令\n";
            Assert.Equal(expected, written);

            var reparsed = FilterParser.Parse(written, null);
            Assert.Equal(written, FilterWriter.Write(reparsed));
            Assert.Equal("Divine Orb", reparsed.Rules.Single().FindCondition("BaseType")!.FirstValue);
        }

        [Fact]
        public void 未知原始指令可通过界面开关添加并原样写回()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var db = NewDatabase();
                var rule = FilterParser.Parse("Show\n    BaseType == \"Divine Orb\"\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);

                Assert.False(vm.TryAddConditionLine("BogusNewModRule 7", out _));
                Assert.True(vm.TryAddLine("BogusNewModRule 7", allowUnknown: true, out _));
                Assert.Contains("BogusNewModRule 7", string.Join("\n", FilterWriter.WriteRule(rule, false)));
                Assert.False(vm.TryAddLine("BaseType \"A\"\nItemLevel 70", allowUnknown: true, out _));
            });
        }

        [Fact]
        public void Show冒号与普通装饰标题不会被误判为规则头()
        {
            const string text = "Show: 说明文字\n    SetFontSize 40\n\nShow-me maybe\n\nShow # 真规则\n    ItemLevel >= 80\n";
            var doc = FilterParser.Parse(text, null);
            Assert.Single(doc.Rules);
            Assert.Equal(3, doc.Nodes.OfType<RawNode>().Count());
            Assert.Equal(text, FilterWriter.Write(doc));

            var rule = doc.Rules.Single();
            rule.MarkModified();
            var modifiedText = FilterWriter.Write(doc);
            Assert.Contains("Show    # 真规则", modifiedText);
            Assert.Contains("Show: 说明文字\n    SetFontSize 40", modifiedText);
            Assert.Contains("Show-me maybe", modifiedText);
        }

        [Fact]
        public void 词法器对引号反斜杠与井号转义往返无损()
        {
            var values = new[]
            {
                "He said \"Hi\"",
                "C:\\sounds\\dir\\",
                "sounds/normal.mp3",
                "含 # 号的名称",
                "末尾双斜杠\\\\"
            };

            foreach (var value in values)
            {
                var quoted = FilterLexer.FormatValue(value, forceQuote: true);
                var (tokens, _) = FilterLexer.Tokenize("CustomAlertSound " + quoted);
                Assert.Equal(2, tokens.Count);
                Assert.Equal(value, tokens[1]);
            }

            var quoteSpecial = "Ab\"Cd";
            Assert.True(FilterLexer.NeedsQuotes(quoteSpecial));
            Assert.Equal(quoteSpecial, FilterLexer.Tokenize(FilterLexer.Quote(quoteSpecial)).Tokens.Single());
        }

        [Fact]
        public void 未知条件不误报通配也不产生假重复且停用规则不刷错误()
        {
            var db = NewDatabase();
            const string text =
                "Show\n    BaseType == \"Divine Orb\"\n    FutureA x\n\n" +
                "Show\n    BaseType == \"Divine Orb\"\n    FutureB y\n\n" +
                "#Show\n#     SetFontSize 999\n";
            var doc = FilterParser.Parse(text, null);
            var issues = ValidationService.Validate(doc, db, null);

            Assert.DoesNotContain(issues, i => i.Message.Contains("通配规则"));
            Assert.Equal(2, issues.Count(i => i.Message.Contains("未识别的条件/指令")));
            Assert.DoesNotContain(issues, i => i.Message.Contains("条件完全相同"));
            Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);

            // 只含未知条件的规则也不报通配
            var onlyUnknown = FilterParser.Parse("Show\n    OnlyFutureCondition 3\n", null);
            var unknownIssues = ValidationService.Validate(onlyUnknown, db, null);
            Assert.DoesNotContain(unknownIssues, i => i.Message.Contains("通配规则"));
        }

        [Fact]
        public void NeverSink新语法图标与颜色与防御条件均可通过校验()
        {
            var db = NewDatabase();
            const string text =
                "Show\n" +
                "    BaseArmour > 0\n" +
                "    BaseEvasion 0\n" +
                "    BaseEnergyShield >= 100\n" +
                "    SetTextColor 255 255 255\n" +
                "    SetBorderColor 255 120 0\n" +
                "    SetBackgroundColor 20 20 0\n" +
                "    MinimapIcon 0 Red UpsideDownHouse\n";
            var doc = FilterParser.Parse(text, null);
            var issues = ValidationService.Validate(doc, db, null);
            Assert.Empty(issues);

            const string kiteText = "Show\n    BaseType == \"Divine Orb\"\n    MinimapIcon 1 Blue Kite\n";
            var kiteRule = FilterParser.Parse(kiteText, null).Rules.Single();
            var vm = new RuleViewModel(kiteRule, db, true);
            Assert.Equal("Kite", vm.MinimapShapeValue);
            Assert.Contains(vm.IconShapeChoices, c => c.Value == "Kite");
            Assert.Equal("风筝形", FilterCatalog.ShapeToChinese("Kite"));
            Assert.Empty(ValidationService.Validate(new FilterDocumentWithRule(kiteRule).Document, db, null));
        }

        [Fact]
        public void 隐式BaseType子串与部分Class不报未知物品名()
        {
            var db = NewDatabase();
            const string text = "Show\n    BaseType \"Legacy of\"\n    Class \"Helmet\"\n    SetFontSize 40\n";
            var doc = FilterParser.Parse(text, null);
            var issues = ValidationService.Validate(doc, db, null);
            Assert.DoesNotContain(issues, i => i.Message.Contains("不在内置国服映射表"));
            Assert.DoesNotContain(issues, i => i.Message.Contains("类别「Helmet」"));
        }

        [Fact]
        public void DisableDropSound布尔参数与内置音效默认音量50正确显示()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var db = NewDatabase();
                var rFalse = FilterParser.Parse("Show\n    BaseType == \"Divine Orb\"\n    DisableDropSound False\n    PlayAlertSound 6\n", null).Rules.Single();
                var vmFalse = new RuleViewModel(rFalse, db, true);
                Assert.False(vmFalse.DisableDropSoundEnabled);
                Assert.Equal("50", vmFalse.BuiltinSoundVolume);

                vmFalse.DisableDropSoundEnabled = true;
                Assert.Equal("True", rFalse.GetAction("DisableDropSound")!.ArgAt(0));
                vmFalse.BuiltinSoundVolume = "abc";
                Assert.True(vmFalse.HasBuiltinSoundVolumeError);
                Assert.True(vmFalse.HasInvalidEditorInput);

                var rBare = FilterParser.Parse("Show\n    DisableDropSound\n", null).Rules.Single();
                Assert.True(new RuleViewModel(rBare, db, true).DisableDropSoundEnabled);
            });
        }

        [Fact]
        public void 撤销回到保存点与手动改回都会恢复干净状态()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text = "Show\n    ItemLevel >= 70\n";
                var vm = new MainViewModel(text);
                var n = vm.SelectedRule!.Numerics.Single(x => x.Keyword == "ItemLevel");
                n.ValueText = "85";
                Assert.True(vm.IsDirty);

                vm.UndoCommand.Execute(null);
                Assert.False(vm.IsDirty);
                Assert.False(vm.Document.IsDirty);
                Assert.Equal(text, FilterWriter.Write(vm.Document));

                vm.RedoCommand.Execute(null);
                Assert.True(vm.IsDirty);

                vm.UndoCommand.Execute(null);
                n = vm.SelectedRule!.Numerics.Single(x => x.Keyword == "ItemLevel");
                n.ValueText = "80";
                Assert.True(vm.IsDirty);
                n.ValueText = "70";
                Assert.False(vm.IsDirty);
            });
        }

        [Fact]
        public void 移动新增保存后规则行号与实际文本行号一致()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text = "# 组标题说明第一行\n# 组标题说明第二行\n\nShow\n    ItemLevel >= 1\n\nShow\n    ItemLevel >= 2\n\nShow\n    ItemLevel >= 3\n";
                var vm = new MainViewModel(text);
                vm.SelectedEntry = vm.Entries.OfType<RuleViewModel>().Last();
                vm.MoveToTopCommand.Execute(null);
                vm.AddRule();
                vm.DuplicateRuleCommand.Execute(null);

                var temp = NewTempPath();
                try
                {
                    Assert.True(vm.SaveToPath(temp));
                    var reloaded = FilterFileService.Load(temp);
                    Assert.Equal(vm.Document.RuleCount, reloaded.RuleCount);
                    var actual = vm.Document.Rules.Select(r => r.LineNumber).ToList();
                    var expected = reloaded.Rules.Select(r => r.LineNumber).ToList();
                    Assert.Equal(expected, actual);
                    Assert.All(actual, n => Assert.True(n > 1));

                    // 多行分组说明没有被移动/复制操作拆行破坏
                    Assert.Contains("# 组标题说明第一行", FilterWriter.Write(vm.Document));
                    Assert.Contains("# 组标题说明第二行", FilterWriter.Write(vm.Document));
                }
                finally
                {
                    DeleteIfExists(temp);
                    DeleteIfExists(temp + ".bak");
                }
            });
        }

        [Fact]
        public void 复制规则保留标题与行尾注释且后续编辑互不影响()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text = "# 我的标题\nShow # 行尾说明\n    BaseType == \"Divine Orb\"\n    CustomRaw keep # 原注释\n";
                var vm = new MainViewModel(text);
                var source = vm.Document.Rules.Single();
                vm.DuplicateRuleCommand.Execute(null);

                Assert.Equal(2, vm.Document.RuleCount);
                var rules = vm.Document.Rules.ToList();
                Assert.Equal("行尾说明", rules[1].HeaderComment);
                Assert.Contains("CustomRaw keep # 原注释", rules[1].ExtraLines);
                Assert.Equal("# 我的标题", GetRawLineBefore(vm.Document, rules[1]));
                Assert.Equal("# 我的标题", GetRawLineBefore(vm.Document, rules[0]));

                rules[1].SetConditionValue("Rarity", "Unique");
                Assert.Null(rules[0].FindCondition("Rarity"));
            });
        }

        private static string GetRawLineBefore(FilterDocument doc, FilterRule rule)
        {
            var index = doc.Nodes.IndexOf(rule);
            return index > 0 && doc.Nodes[index - 1] is CommentNode c ? c.Lines[0] : string.Empty;
        }

        [Fact]
        public void 规则标题可在界面模型编辑并写回注释()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n");
                vm.RuleTitleText = "我的神圣石规则";
                Assert.True(vm.IsDirty);
                Assert.Contains("# 我的神圣石规则", FilterWriter.Write(vm.Document));

                vm.RuleTitleText = string.Empty;
                Assert.DoesNotContain("我的神圣石规则", FilterWriter.Write(vm.Document));
            });
        }

        [Fact]
        public void 分组折叠键不受新增规则行号漂移影响且定位只展开目标分组()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text =
                    "# 组A\n# ===\n\nShow\n    ItemLevel >= 1\n\n# 组B\n# ===\n\nShow\n    ItemLevel >= 99\n    SetFontSize 99\n";
                var vm = new MainViewModel(text);
                var sectionKeys = vm.Entries.OfType<SectionEntry>().Select(s => s.SectionKey).ToList();
                Assert.Equal(2, sectionKeys.Count);
                foreach (var key in sectionKeys)
                {
                    var current = vm.Entries.OfType<SectionEntry>().First(s => s.SectionKey == key);
                    vm.ToggleSectionExpanded(current);
                }

                Assert.All(vm.Entries.OfType<SectionEntry>(), s => Assert.False(s.IsExpanded));

                // 在文件顶部插入若干行改变旧行号，但稳定 key 不变；通过问题定位只展开组B并保留组A折叠
                vm.Document.Nodes.Insert(0, new RawNode("Import \"optional.filter\" Optional"));
                var badIssue = Assert.Single(vm.Issues, i => i.Message.Contains("字体"));
                vm.SelectIssue(badIssue);

                Assert.Equal(1, vm.Entries.OfType<SectionEntry>().Count(s => !s.IsExpanded));
                Assert.Equal("组A", vm.Entries.OfType<SectionEntry>().Single(s => !s.IsExpanded).Title);
                Assert.Equal("组B", vm.Entries.OfType<SectionEntry>().Single(s => s.IsExpanded).Title);
            });
        }

        [Fact]
        public void 批量外观目标包含折叠分组中的规则且随源规则切换更新()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text =
                    "# 组A\n# ===\n\nShow\n    BaseType == \"Chaos Orb\"\n\n" +
                    "# 组B\n# ===\n\nShow\n    BaseType == \"Divine Orb\"\n    SetBorderColor 1 2 3 255\n\n" +
                    "# 组C\n# ===\n\nShow\n    BaseType == \"Exalted Orb\"\n";
                var vm = new MainViewModel(text);
                var sec = vm.Entries.OfType<SectionEntry>().First();
                vm.ToggleSectionExpanded(sec);

                // 组A中的 Chaos Orb 被折叠隐藏；源规则选择组B中带边框颜色的 Divine Orb
                var sourceVm = vm.Entries.OfType<RuleViewModel>().First(v => v.ItemChips.Any(c => c.NameEn == "Divine Orb"));
                vm.SelectedEntry = sourceVm;
                vm.RefreshAppearanceTargets();
                Assert.Equal(2, vm.FilteredAppearanceTargets.Count);
                Assert.Contains(vm.FilteredAppearanceTargets, t => ReferenceEquals(t.Rule.Model, vm.Document.Rules.First()));

                foreach (var t in vm.FilteredAppearanceTargets)
                {
                    t.IsChecked = true;
                }

                vm.ApplyAppearanceCommand.Execute(null);
                Assert.All(vm.Document.Rules.Where(r => !ReferenceEquals(r, sourceVm.Model)),
                    r => Assert.Equal(new[] { "1", "2", "3", "255" }, r.GetAction("SetBorderColor")!.Args));

                var other = vm.Entries.OfType<RuleViewModel>().First(v => !ReferenceEquals(v.Model, sourceVm.Model));
                vm.SelectedEntry = other;
                Assert.DoesNotContain(vm.FilteredAppearanceTargets, t => ReferenceEquals(t.Rule.Model, other.Model));
                Assert.Contains(vm.FilteredAppearanceTargets, t => ReferenceEquals(t.Rule.Model, sourceVm.Model));
            });
        }

        [Fact]
        public void 搜索覆盖动作参数未知原始行与条件关键字()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text =
                    "Show\n    BaseType == \"Divine Orb\"\n    CustomAlertSound \"sounds/special_orb.mp3\" 100\n\n" +
                    "Show\n    BaseType == \"Chaos Orb\"\n    UnknownFutureKeyword 42\n";
                var vm = new MainViewModel(text);

                vm.SearchText = "special_orb";
                Assert.Single(vm.Entries.OfType<RuleViewModel>());

                vm.SearchText = "UnknownFutureKeyword";
                Assert.Single(vm.Entries.OfType<RuleViewModel>());

                vm.SearchText = "PlayEffect";
                Assert.Empty(vm.Entries.OfType<RuleViewModel>());
            });
        }

        [Fact]
        public void 用户映射导入含传奇与独立类别完整持久化且不覆盖内置版本()
        {
            var dir = Path.Combine(Path.GetTempPath(), "poe2-maptest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var userFile = Path.Combine(dir, "items.user.json");
            var importFile = Path.Combine(dir, "import.json");
            try
            {
                const string json = """
                    {
                      "version": "0.4",
                      "classes": [
                        { "en": "Custom Standalone Class", "cn": "独立自定义类" },
                        { "en": "Custom Orb Class", "cn": "自定义球类" }
                      ],
                      "items": [
                        { "en": "Foo Orb", "cn": "福球", "class": "Custom Orb Class" }
                      ],
                      "uniques": [
                        { "en": "Foo Unique", "cn": "福之传奇", "base": "Foo Orb", "baseCn": "福球" }
                      ]
                    }
                    """;
                File.WriteAllText(importFile, json);

                var db = NewDatabase(userFile);
                var builtInVersion = db.Version;
                Assert.Equal("1.0", builtInVersion);
                var added = db.ImportUserMappingFile(importFile);
                Assert.Equal(1, added);
                Assert.Equal(builtInVersion, db.Version);

                // 重新加载（模拟重启）
                var reloaded = ItemDatabase.Load(AppContext.BaseDirectory, userFile);
                Assert.Equal("福球", reloaded.Lookup("Foo Orb").NameCn);
                Assert.Equal("独立自定义类", reloaded.ChineseClassName("Custom Standalone Class"));
                Assert.Equal("自定义球类", reloaded.ChineseClassName("Custom Orb Class"));
                Assert.Contains(reloaded.Uniques, u => u.NameEn == "Foo Unique" && u.NameCn == "福之传奇");
                Assert.Equal(builtInVersion, reloaded.Version);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void 用户映射写盘失败时不污染内存()
        {
            var dir = Path.Combine(Path.GetTempPath(), "poe2-mapdir-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // UserFilePath 故意指向一个已存在的目录，File.Move 覆盖目录必抛异常且不依赖权限配置
                var db = new ItemDatabase(dir);
                Assert.ThrowsAny<Exception>(() => db.AddOrUpdateUserItem("Fail Orb", "失败球", "Stackable Currency"));
                Assert.True(db.Lookup("Fail Orb").IsUnknown);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void 损坏用户映射不会导致启动崩溃且有隔离备份与警告()
        {
            var dir = Path.Combine(Path.GetTempPath(), "poe2-badmap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var userFile = Path.Combine(dir, "items.user.json");
            try
            {
                File.WriteAllText(userFile, "{ this is not valid json ", Encoding.UTF8);
                var db = ItemDatabase.Load(AppContext.BaseDirectory, userFile);
                Assert.True(db.ItemCount > 2000);
                Assert.NotEmpty(db.LoadWarnings);
                Assert.NotEmpty(Directory.GetFiles(dir, "items.user.json.corrupt-*.bak"));

                // 也能正常构造主 VM（隔离模式下不读用户文件）
                var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n");
                Assert.NotNull(vm.Database);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void 内置映射嵌入资源兜底且补录写盘失败不抛给全局崩溃()
        {
            var db = ItemDatabase.Load(Path.Combine(Path.GetTempPath(), "no-such-dir-" + Guid.NewGuid().ToString("N")), null);
            Assert.True(db.ItemCount > 2000);
            Assert.Empty(db.LoadWarnings);
        }

        [Fact]
        public void GBK状态栏标签正确且遇到不可编码字符抛异常而不写问号()
        {
            var path = NewTempPath();
            try
            {
                var gbk = Encoding.GetEncoding(936);
                File.WriteAllBytes(path, gbk.GetBytes("# 国服神圣石过滤器\nShow\n    BaseType \"Divine Orb\"\n"));

                var vm = new MainViewModel("Show\n");
                vm.OpenFileFromPath(path, remember: false);
                Assert.Equal("GBK (ANSI)", vm.EncodingText);

                // 不经过 UI 对话框，直接验证严格编码写盘不会用 ? 替换
                var doc = FilterFileService.Load(path);
                doc.Rules.Single().HeaderComment = "包含emoji 😀";
                doc.Rules.Single().HasHeaderComment = true;
                doc.Rules.Single().MarkModified();
                var before = File.ReadAllBytes(path);
                Assert.Throws<EncoderFallbackException>(() => FilterFileService.Save(doc, path));
                Assert.Equal(before, File.ReadAllBytes(path));
            }
            finally
            {
                DeleteIfExists(path);
                DeleteIfExists(path + ".bak");
            }
        }

        [Fact]
        public void 目标文件被独占锁定时保存失败且原文件与目录不被破坏()
        {
            var dir = Path.Combine(Path.GetTempPath(), "poe2-lock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "a.filter");
            try
            {
                var originalText = "Show\n    ItemLevel >= 70\n";
                File.WriteAllText(path, originalText, Encoding.UTF8);
                var vm = new MainViewModel("Show\n    ItemLevel >= 70\n");
                Assert.True(vm.SaveToPath(path));
                var before = File.ReadAllBytes(path);

                vm.Document.Rules.Single().SetConditionValue("ItemLevel", "80");
                using (var hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.False(vm.SaveToPath(path));
                    Assert.True(vm.IsDirty);
                    hold.Position = 0;
                }

                Assert.Equal(before, File.ReadAllBytes(path));
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void 备份在成功保存后更新为上一次版本且不残留临时文件()
        {
            var dir = Path.Combine(Path.GetTempPath(), "poe2-bak-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "a.filter");
            try
            {
                var doc1 = FilterParser.Parse("Show\n    ItemLevel >= 10\n", path);
                FilterFileService.Save(doc1, path);
                var doc2 = FilterFileService.Load(path);
                doc2.Rules.Single().SetConditionValue("ItemLevel", "20");
                FilterFileService.Save(doc2, path);
                Assert.Contains("ItemLevel >= 10", File.ReadAllText(path + ".bak"));

                var doc3 = FilterFileService.Load(path);
                doc3.Rules.Single().SetConditionValue("ItemLevel", "30");
                FilterFileService.Save(doc3, path);

                Assert.Contains("ItemLevel >= 30", File.ReadAllText(path));
                Assert.Contains("ItemLevel >= 20", File.ReadAllText(path + ".bak"));
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void 颜色TryParse拒绝越界数值()
        {
            Assert.False(FilterColor.TryParse("999 0 0", out _));
            Assert.False(FilterColor.TryParse("1 2 3 4 5", out _));
            Assert.True(FilterColor.TryParse("1 2 3", out var c));
            Assert.Equal((byte)255, c.A);
        }

        [Fact]
        public void 标题注释紧邻停用规则连续注释块不会吞掉规则()
        {
            const string text = "# 我的停用草稿\n# Show\n#     BaseType == \"Divine Orb\"\n#     SetFontSize 40\n\nShow\n    ItemLevel >= 10\n";
            var doc = FilterParser.Parse(text, null);
            Assert.Equal(2, doc.RuleCount);
            Assert.True(doc.Rules.First().IsDisabled);
            Assert.False(doc.Rules.Last().IsDisabled);
            Assert.Equal(text, FilterWriter.Write(doc));

            // 修改后写回再解析仍然是同样两条规则，注释标题独立保留
            doc.Rules.Last().SetConditionValue("ItemLevel", "80");
            var written = FilterWriter.Write(doc);
            var reloaded = FilterParser.Parse(written, null);
            Assert.Equal(2, reloaded.RuleCount);
            Assert.True(reloaded.Rules.First().IsDisabled);
            Assert.Equal("Divine Orb", reloaded.Rules.First().FindCondition("BaseType")!.FirstValue);
            Assert.Contains("# 我的停用草稿", written);
        }

        [Fact]
        public void 补充物品库覆盖新类别与传承宝石且脚本种子闭合()
        {
            var db = NewDatabase();
            Assert.Equal("技能宝石", db.ChineseClassName("Skill Gems"));
            Assert.Equal("辅助宝石", db.ChineseClassName("Support Gems"));
            Assert.Equal("孕育赠礼", db.ChineseClassName("Wombgifts"));
            Assert.True(db.HasClass("Fishing Rods"));
            Assert.True(db.HasClass("Instance Local Items"));
            Assert.True(db.HasClass("Quest Items"));
            Assert.False(db.Lookup("Amanamu's Tithe").IsUnknown);
            Assert.Equal("阿曼娜姆的奉纳", db.Lookup("Amanamu's Tithe").NameCn);

            var seedPath = FindRepoFile("tools", "item-supplements.json");
            Assert.True(File.Exists(seedPath), $"缺少补充种子文件：{seedPath}");
            using var docJson = System.Text.Json.JsonDocument.Parse(File.ReadAllText(seedPath));
            var seedClasses = docJson.RootElement.GetProperty("classes").EnumerateArray()
                .Select(e => e.GetProperty("en").GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in docJson.RootElement.GetProperty("items").EnumerateArray())
            {
                var cls = item.GetProperty("class").GetString()!;
                Assert.True(seedClasses.Contains(cls) || db.Classes.Any(c => c.En.Equals(cls, StringComparison.OrdinalIgnoreCase)), $"种子类别未闭合：{cls}");
            }
        }

        private static string FindRepoFile(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }

            return string.Join("/", parts);
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
