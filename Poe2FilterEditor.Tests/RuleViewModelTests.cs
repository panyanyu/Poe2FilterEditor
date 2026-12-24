using System;
using System.IO;
using System.Linq;
using System.Threading;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Tests
{
    public class RuleViewModelTests
    {
        /// <summary>WPF 画刷等对象需要在 STA 线程创建。</summary>
        internal static void RunSta(Action action)
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (failure != null)
            {
                throw new InvalidOperationException("STA 线程内断言失败", failure);
            }
        }

        private static (ItemDatabase Database, FilterRule Rule) LoadDivineRule()
        {
            var database = ItemDatabase.Load(AppContext.BaseDirectory,
                Path.Combine(Path.GetTempPath(), "poe2-vm-" + Guid.NewGuid().ToString("N") + ".json"));

            var document = FilterParser.Parse(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "xx-0.4.filter")), null);

            var rule = document.Rules.First(r =>
                r.Conditions.Any(c => c.Keyword == "BaseType" && c.Values.Contains("Divine Orb")));

            return (database, rule);
        }

        [Fact]
        public void 物品标签显示中文名并保留英文内部名()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                var chip = vm.ItemChips.Single();
                Assert.Equal("神圣石", chip.Display);
                Assert.Equal("Divine Orb", chip.NameEn);
                Assert.False(chip.IsUnknown);
                Assert.Equal("显示", vm.BadgeText);
            });
        }

        [Fact]
        public void 移除物品标签后规则文本同步更新()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.RemoveItem("Divine Orb");

                Assert.Empty(vm.ItemChips);
                Assert.Null(rule.FindCondition("BaseType"));
                Assert.DoesNotContain("Divine Orb", vm.RuleText);
                Assert.True(rule.IsModified);
            });
        }

        [Fact]
        public void 添加物品不会重复写入同一个英文名()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);
                var chaos = database.Lookup("Chaos Orb");

                vm.AddItems(new[] { chaos, chaos });

                var values = rule.FindCondition("BaseType")!.Values;
                Assert.Equal(2, values.Count);
                Assert.Contains("Chaos Orb", values);
                Assert.Contains("Divine Orb", values);
            });
        }

        [Fact]
        public void 修改颜色后动作参数被规范化()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.BorderColor = new FilterColor(1, 2, 3, 4);

                var action = rule.GetAction("SetBorderColor")!;
                Assert.Equal(new[] { "1", "2", "3", "4" }, action.Args);
                Assert.Contains("SetBorderColor 1 2 3 4", vm.RuleText);
            });
        }

        [Fact]
        public void 停用后规则整块注释且保留全部条件()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.SetDisabled(true);

                var lines = vm.RuleText.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                Assert.All(lines, line => Assert.StartsWith("#", line));
                Assert.Contains(lines, line => line.Contains("Divine Orb"));
                Assert.Contains(lines, line => line.Contains("CustomAlertSound"));
            });
        }

        [Fact]
        public void 按传奇添加会写入基底与传奇稀有度()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                var headhunter = database.Uniques.First(u => u.NameEn == "Headhunter");
                var waistgate = database.Uniques.First(u => u.NameEn == "Waistgate");

                vm.AddUniques(new[] { headhunter, waistgate });

                Assert.Equal("Unique", rule.FindCondition("Rarity")!.FirstValue);
                var bases = rule.FindCondition("BaseType")!.Values;
                Assert.Contains("Heavy Belt", bases);
                Assert.Single(bases.Where(b => b == "Heavy Belt"));

                Assert.Contains("Rarity Unique", vm.RuleText);
                Assert.Contains("Heavy Belt", vm.RuleText);
                Assert.Contains("猎首", vm.UniqueHitSummary);
                Assert.True(vm.HasUniqueHits);
            });
        }

        [Fact]
        public void 移除基底后传奇命中提示消失()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.AddUniques(new[] { database.Uniques.First(u => u.NameEn == "Headhunter") });
                Assert.True(vm.HasUniqueHits);

                vm.RemoveItem("Heavy Belt");
                Assert.False(vm.HasUniqueHits);
                Assert.Equal(string.Empty, vm.UniqueHitSummary);
            });
        }

        [Fact]
        public void 设置音效路径不会与可选音效并存()
        {
            RunSta(() =>
            {
                var database = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-sound-" + Guid.NewGuid().ToString("N") + ".json"));
                var document = FilterParser.Parse(
                    "Show\n    Class \"Currency\"\n    CustomAlertSoundOptional \"sounds/a.mp3\" 300\n", null);
                var rule = document.Rules.Single();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.SoundPath = "sounds/b.mp3";

                var action = Assert.Single(rule.Actions);
                Assert.Equal("CustomAlertSoundOptional", action.Keyword);
                Assert.Equal("sounds/b.mp3", action.ArgAt(0));
                Assert.Equal("300", action.ArgAt(1));
                Assert.Null(rule.GetAction("CustomAlertSound"));
            });
        }

        [Fact]
        public void 数值条件输入非法值时会标记错误()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);
                var itemLevel = vm.Numerics.Single(n => n.Keyword == "ItemLevel");

                itemLevel.IsEnabled = true;
                itemLevel.ValueText = "abc";
                Assert.True(itemLevel.HasError);
                Assert.Null(rule.FindCondition("ItemLevel"));

                itemLevel.ValueText = "82";
                Assert.False(itemLevel.HasError);
                Assert.Equal("82", rule.FindCondition("ItemLevel")!.FirstValue);
            });
        }

        [Fact]
        public void 稀有度与数值条件可写入并移除()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.RarityValue = "Unique";
                Assert.Equal("Unique", rule.FindCondition("Rarity")!.FirstValue);
                Assert.Contains("传奇", vm.Subline);

                vm.RarityValue = string.Empty;
                Assert.Null(rule.FindCondition("Rarity"));

                var itemLevel = vm.Numerics.Single(n => n.Keyword == "ItemLevel");
                itemLevel.IsEnabled = true;
                itemLevel.ValueText = "82";

                var condition = rule.FindCondition("ItemLevel")!;
                Assert.Equal("82", condition.FirstValue);
                Assert.Equal(CompareOp.GreaterOrEqual, condition.Op);

                itemLevel.IsEnabled = false;
                Assert.Null(rule.FindCondition("ItemLevel"));
            });
        }

        [Fact]
        public void 音效状态会按当前过滤器路径解析相对路径()
        {
            RunSta(() =>
            {
                var database = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-soundctx-" + Guid.NewGuid().ToString("N") + ".json"));
                var dir = Path.Combine(Path.GetTempPath(), "poe2-sounddir-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(dir, "sounds"));

                try
                {
                    File.WriteAllBytes(Path.Combine(dir, "sounds", "a.mp3"), new byte[] { 1 });
                    var document = FilterParser.Parse(
                        "Show\n    Class \"Currency\"\n    CustomAlertSound \"sounds/a.mp3\" 300\n", null);
                    var vm = new RuleViewModel(document.Rules.Single(), database, showChinese: true);

                    Assert.Contains("未找到", vm.SoundStatus);
                    vm.SetFilePath(Path.Combine(dir, "x.filter"));
                    Assert.Contains("已找到", vm.SoundStatus);
                }
                finally
                {
                    Directory.Delete(dir, true);
                }
            });
        }

        [Fact]
        public void 旧归一化属性不再删除规则文本中的比较符()
        {
            RunSta(() =>
            {
                var database = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-norm-" + Guid.NewGuid().ToString("N") + ".json"));
                var document = FilterParser.Parse("Show\n    Class == \"Currency\"\n    ItemLevel >= 80\n", null);
                var vm = new RuleViewModel(document.Rules.Single(), database, showChinese: true);

                Assert.Contains("==", vm.RuleText);
                vm.NormalizeOperators = true;
                vm.RefreshText();
                Assert.Contains("==", vm.RuleText);
                Assert.Contains(">=", vm.RuleText);
            });
        }

        [Fact]
        public void 三态切换同步徽标与显示状态()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.MatchMode = "Disabled";
                Assert.True(vm.IsDisabled);
                Assert.Equal("已停用", vm.BadgeText);

                vm.MatchMode = "Hide";
                Assert.False(vm.IsDisabled);
                Assert.False(vm.IsShow);
                Assert.Equal("隐藏", vm.BadgeText);

                vm.MatchMode = "Show";
                Assert.True(vm.IsShow);
                Assert.False(vm.IsDisabled);
                Assert.Equal("显示", vm.BadgeText);

                vm.IsModeHide = true;
                Assert.True(vm.IsModeHide);
                Assert.False(vm.IsModeShow);
                Assert.False(vm.IsModeDisabled);
                Assert.Equal("Hide", vm.MatchMode);

                vm.IsModeDisabled = true;
                Assert.True(vm.IsModeDisabled);
                Assert.Equal("Disabled", vm.MatchMode);
            });
        }

        [Fact]
        public void 副标题包含堆叠与物等条件避免同名卡片无法区分()
        {
            RunSta(() =>
            {
                var db = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-sub-" + Guid.NewGuid().ToString("N") + ".json"));
                var r1 = FilterParser.Parse("Show\n    BaseType == \"Gold\"\n    StackSize >= 5000\n", null).Rules.Single();
                var r2 = FilterParser.Parse("Show\n    BaseType == \"Gold\"\n    StackSize >= 500\n    ItemLevel >= 80\n", null).Rules.Single();
                var vm1 = new RuleViewModel(r1, db, true);
                var vm2 = new RuleViewModel(r2, db, true);
                Assert.NotEqual(vm1.Subline, vm2.Subline);
                Assert.Contains("堆叠", vm1.Subline);
                Assert.Contains("物等", vm2.Subline);
            });
        }

        [Fact]
        public void 多行BaseType合并展示且增删替换不会残留隐藏行()
        {
            RunSta(() =>
            {
                var db = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-mb-" + Guid.NewGuid().ToString("N") + ".json"));
                var rule = FilterParser.Parse("Show\n    BaseType == \"Divine Orb\"\n    BaseType == \"Chaos Orb\"\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);

                Assert.Equal(2, vm.ItemChips.Count);

                vm.RemoveItem("Divine Orb");
                Assert.Single(rule.FindConditions("BaseType"));
                Assert.Single(vm.ItemChips, c => c.NameEn == "Chaos Orb");

                vm.ReplaceItems(new[] { "Divine Orb", "Exalted Orb" });
                Assert.Equal(new[] { "Divine Orb", "Exalted Orb" }, rule.FindCondition("BaseType")!.Values);
                Assert.Single(rule.FindConditions("BaseType"));

                vm.ReplaceItems(Array.Empty<string>());
                Assert.False(rule.FindConditions("BaseType").Any());
            });
        }

        [Fact]
        public void 基底默认精确匹配可切换包含匹配()
        {
            RunSta(() =>
            {
                var db = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-bte-" + Guid.NewGuid().ToString("N") + ".json"));
                var rule = FilterParser.Parse("Show\n    Rarity Rare\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);

                Assert.True(vm.BaseTypeExact);
                vm.AddItems(new[] { db.Lookup("Heavy Belt") });
                Assert.Equal(CompareOp.Equal, rule.FindCondition("BaseType")!.Op);
                Assert.Contains("==", vm.RuleText);

                vm.BaseTypeExact = false;
                Assert.Equal(CompareOp.Implicit, rule.FindCondition("BaseType")!.Op);
                Assert.DoesNotContain("==", vm.RuleText);
            });
        }

        [Fact]
        public void 内置提示音与Continue动作在面板可见且可完整移除()
        {
            RunSta(() =>
            {
                var db = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-bsnd-" + Guid.NewGuid().ToString("N") + ".json"));
                var rule = FilterParser.Parse(
                    "Show\n    BaseType == \"Gold\"\n    PlayAlertSound 3 300\n    DisableDropSound\n    Continue\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);

                Assert.True(vm.HasBuiltinSound);
                Assert.True(vm.HasSound);
                Assert.True(vm.DisableDropSoundEnabled);
                Assert.Contains("内置提示音", vm.SoundStatus);
                Assert.DoesNotContain("未单独设置", vm.SoundStatus);
                Assert.Contains(vm.OtherActions, s => s.Contains("Continue"));

                vm.BuiltinSoundId = "6";
                vm.BuiltinSoundVolume = "250";
                Assert.Equal(new[] { "6", "250" }, rule.GetAction("PlayAlertSound")!.Args);

                vm.RemoveAllSounds();
                Assert.Null(rule.GetAction("PlayAlertSound"));
                Assert.False(vm.HasBuiltinSound);
                Assert.False(vm.HasSound);
            });
        }

        [Fact]
        public void 字号非法输入标红保留草稿合法后实时恢复预览()
        {
            RunSta(() =>
            {
                var (database, rule) = LoadDivineRule();
                var vm = new RuleViewModel(rule, database, showChinese: true);

                vm.FontSizeText = "50";
                Assert.True(vm.HasFontSizeError);
                Assert.Equal("50", vm.FontSizeText);

                vm.FontSizeText = "45";
                Assert.False(vm.HasFontSizeError);
                Assert.Equal("45", rule.GetAction("SetFontSize")!.ArgAt(0));
                Assert.Equal(32, vm.PreviewFontSize);
            });
        }

        [Fact]
        public void 高级条件指令可追加并同步数值子控件()
        {
            RunSta(() =>
            {
                var db = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-advc-" + Guid.NewGuid().ToString("N") + ".json"));
                var rule = FilterParser.Parse("Show\n    BaseType == \"Heavy Belt\"\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, db, true);

                Assert.True(vm.TryAddConditionLine("UnidentifiedItemTier >= 5", out _));
                var n = vm.Numerics.Single(x => x.Keyword == "UnidentifiedItemTier");
                Assert.True(n.IsEnabled);
                Assert.Equal("5", n.ValueText);

                Assert.False(vm.TryAddConditionLine("BogusNotARealCondition 1", out _));
            });
        }
    }

    public class MainViewModelUxTests
    {
        [Fact]
        public void 新增规则默认是注释停用草稿不会截胡掉落()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n");
                var original = vm.Document.Rules.First();
                vm.AddRule();

                Assert.Equal(2, vm.Document.RuleCount);
                var added = vm.SelectedRule!.Model;
                Assert.NotSame(original, added);
                Assert.True(added.IsDisabled);
                Assert.True(vm.IsDirty);
                Assert.All(vm.SelectedRule.RuleText.Split('\n'), line => Assert.StartsWith("#", line.TrimEnd('\r')));
                Assert.DoesNotContain(vm.Issues, i => i.Rule == added && i.Message.Contains("没有任何过滤条件"));
            });
        }

        [Fact]
        public void 撤销重做保持选中规则位置不跳回第一条()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n\nShow\n    BaseType == \"Chaos Orb\"\n\nShow\n    BaseType == \"Exalted Orb\"\n");
                var third = vm.Entries.OfType<RuleViewModel>().Last();
                vm.SelectedEntry = third;
                third.RarityValue = "Rare";
                Assert.True(vm.CanUndo);

                vm.UndoCommand.Execute(null);
                Assert.NotNull(vm.SelectedRule);
                Assert.Equal("Exalted Orb", vm.SelectedRule!.Model.FindCondition("BaseType")!.FirstValue);

                vm.RedoCommand.Execute(null);
                Assert.Equal("Rare", vm.SelectedRule!.Model.FindCondition("Rarity")!.FirstValue);
            });
        }

        [Fact]
        public void 连续打字合并为一次撤销()
        {
            RuleViewModelTests.RunSta(() =>
            {
                var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n");
                var n = vm.SelectedRule!.Numerics.Single(x => x.Keyword == "ItemLevel");
                n.IsEnabled = true;
                n.ValueText = "8";
                n.ValueText = "85";
                Assert.Equal("85", vm.SelectedRule.Model.FindCondition("ItemLevel")!.FirstValue);

                vm.UndoCommand.Execute(null);
                Assert.Null(vm.SelectedRule.Model.FindCondition("ItemLevel"));
            });
        }

        [Fact]
        public void 搜索支持分组名与规则注释标题并同步过滤预览()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text = "# [[2600]] Currency - Regular Tier\n\n# 神圣石高价值分层\nShow\n    BaseType == \"Divine Orb\"\n\n# 混沌石\nShow\n    BaseType == \"Chaos Orb\"\n";
                var vm = new MainViewModel(text);

                vm.SearchText = "[[2600]]";
                // 按分组名搜索能找到该分组下全部规则（本例两条都在该分组下）
                Assert.Equal(2, vm.Entries.OfType<RuleViewModel>().Count());

                vm.SearchText = "神圣石高价值分层";
                Assert.Single(vm.Entries.OfType<RuleViewModel>());
                Assert.All(vm.PreviewBlocks, b => Assert.True(b.IsRule));
                Assert.Single(vm.PreviewBlocks);
            });
        }

        [Fact]
        public void 单击问题自动清除搜索定位规则并切到对应页签()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text = "Show\n    BaseType == \"Divine Orb\"\n\nShow\n    BaseType == \"Chaos Orb\"\n    SetFontSize 99\n";
                var vm = new MainViewModel(text);
                var badIssue = Assert.Single(vm.Issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("字体"));
                Assert.DoesNotContain(vm.FilteredIssues, i => i.Severity == IssueSeverity.Info);

                vm.SearchText = "不存在的词xyz";
                Assert.Empty(vm.Entries.OfType<RuleViewModel>());

                vm.SelectIssue(badIssue);
                Assert.Equal(string.Empty, vm.SearchText);
                Assert.NotNull(vm.SelectedRule);
                Assert.Equal("Chaos Orb", vm.SelectedRule!.Model.FindCondition("BaseType")!.FirstValue);
                Assert.Equal(1, vm.SelectedTabIndex);
            });
        }

        [Fact]
        public void 批量同步外观只改外观不改目标规则条件()
        {
            RuleViewModelTests.RunSta(() =>
            {
                const string text = "Show\n    BaseType == \"Divine Orb\"\n    SetBorderColor 10 20 30 255\n\nShow\n    BaseType == \"Chaos Orb\"\n    SetBorderColor 255 0 0 255\n";
                var vm = new MainViewModel(text);
                vm.RefreshAppearanceTargets();
                Assert.NotEmpty(vm.FilteredAppearanceTargets);
                foreach (var t in vm.FilteredAppearanceTargets)
                {
                    t.IsChecked = true;
                }

                vm.ApplyAppearanceCommand.Execute(null);

                var target = vm.Document.Rules.Last();
                Assert.Equal(new[] { "10", "20", "30", "255" }, target.GetAction("SetBorderColor")!.Args);
                Assert.Equal("Chaos Orb", target.FindCondition("BaseType")!.FirstValue);

                vm.UndoCommand.Execute(null);
                Assert.Equal(new[] { "255", "0", "0", "255" }, vm.Document.Rules.Last().GetAction("SetBorderColor")!.Args);
            });
        }

        [Fact]
        public void 各窗口纯离屏布局与关键绑定路径反射检查()
        {
            RuleViewModelTests.RunSta(() =>
            {
                if (System.Windows.Application.Current == null)
                {
                    var app = new System.Windows.Application();
                    app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/Poe2FilterEditor;component/Themes/Dark.xaml")
                    });
                }

                void Layout(System.Windows.FrameworkElement el)
                {
                    el.Measure(new System.Windows.Size(1180, 720));
                    el.Arrange(new System.Windows.Rect(0, 0, 1180, 720));
                    el.UpdateLayout();
                }

                // 不 Show、不 Close、不 EnsureHandle：全程纯内存离屏，窗口从不创建也不写 settings.json
                var main = new Poe2FilterEditor.Views.MainWindow { Width = 1180, Height = 720 };
                var vm = Assert.IsType<MainViewModel>(main.DataContext);
                var tabs = Assert.IsType<System.Windows.Controls.TabControl>(main.FindName("EditTabs"));

                // 1. 确认 TabControl 未覆盖本地 DataContext（继承 MainViewModel），SelectedIndex 绑定路径正确
                var tabsDcSource = System.Windows.DependencyPropertyHelper.GetValueSource(tabs, System.Windows.FrameworkElement.DataContextProperty);
                Assert.NotEqual(System.Windows.BaseValueSource.Local, tabsDcSource.BaseValueSource);
                AssertBindingPath(tabs, System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, "SelectedTabIndex");

                // 2. 三态 RadioButton 绑定到 RuleViewModel 的布尔属性
                AssertBindingPath(main.FindName("ModeShowRadio") as System.Windows.FrameworkElement, System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, "IsModeShow");
                AssertBindingPath(main.FindName("ModeHideRadio") as System.Windows.FrameworkElement, System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, "IsModeHide");
                AssertBindingPath(main.FindName("ModeDisabledRadio") as System.Windows.FrameworkElement, System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, "IsModeDisabled");

                // 3. 遍历三个页签布局，并收集所有 "DataContext.XXX" 绑定，反射确认 MainViewModel 上有对应属性
                var crossVmBindings = new List<string>();
                foreach (var item in tabs.Items.Cast<object>())
                {
                    if (item is System.Windows.Controls.TabItem tabItem && tabItem.Content is System.Windows.FrameworkElement content)
                    {
                        Layout(content);
                        foreach (var dep in LogicalDescendants(content))
                        {
                            foreach (var dp in BindingDps)
                            {
                                var path = (dep as System.Windows.FrameworkElement)?.GetBindingExpression(dp)?.ParentBinding?.Path?.Path;
                                if (path != null && path.StartsWith("DataContext.", StringComparison.Ordinal))
                                {
                                    crossVmBindings.Add(path.Substring("DataContext.".Length));
                                }
                            }
                        }
                    }
                }

                Assert.NotEmpty(crossVmBindings);
                foreach (var prop in crossVmBindings.Distinct())
                {
                    Assert.NotNull(typeof(MainViewModel).GetProperty(prop));
                }

                // 4. 显示问题栏再走一遍布局
                Assert.NotNull(main.FindName("IssuesList"));
                Layout(main);

                // 5. 其它弹窗纯离屏布局
                var pickerDb = ItemDatabase.Load(AppContext.BaseDirectory,
                    Path.Combine(Path.GetTempPath(), "poe2-xaml-" + Guid.NewGuid().ToString("N") + ".json"));
                var picker = new Poe2FilterEditor.Views.ItemPickerWindow(pickerDb, PickerMode.Items, new[] { "Divine Orb" }, true);
                picker.Measure(new System.Windows.Size(900, 640));
                picker.Arrange(new System.Windows.Rect(0, 0, 900, 640));
                picker.UpdateLayout();

                var cp = new Poe2FilterEditor.Views.ColorPickerWindow("边框颜色", FilterColor.White);
                cp.Measure(new System.Windows.Size(330, 460));
                cp.Arrange(new System.Windows.Rect(0, 0, 330, 460));
                cp.UpdateLayout();

                var settings = new Poe2FilterEditor.Views.SettingsWindow(vm);
                settings.Measure(new System.Windows.Size(540, 530));
                settings.Arrange(new System.Windows.Rect(0, 0, 540, 530));
                settings.UpdateLayout();
            });
        }

        private static readonly System.Windows.DependencyProperty[] BindingDps =
        {
            System.Windows.Controls.TextBox.TextProperty,
            System.Windows.Controls.Button.CommandProperty,
            System.Windows.Controls.ItemsControl.ItemsSourceProperty,
            System.Windows.Controls.TextBlock.TextProperty
        };

        private static void AssertBindingPath(System.Windows.FrameworkElement? element, System.Windows.DependencyProperty dp, string expectedPath)
        {
            Assert.NotNull(element);
            var be = element!.GetBindingExpression(dp);
            Assert.NotNull(be);
            Assert.Equal(expectedPath, be!.ParentBinding.Path.Path);
        }

        private static IEnumerable<System.Windows.DependencyObject> LogicalDescendants(System.Windows.DependencyObject root)
        {
            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
            {
                yield return child;
                foreach (var sub in LogicalDescendants(child))
                {
                    yield return sub;
                }
            }
        }
    }
}
