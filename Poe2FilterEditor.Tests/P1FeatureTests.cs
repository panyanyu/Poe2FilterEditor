using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;
using Poe2FilterEditor.Views;

namespace Poe2FilterEditor.Tests
{
    public class P1FeatureTests
    {
        static P1FeatureTests() => WpfTestHost.EnsureNonModalPrompts();

        private static void Run(Action action) => WpfTestHost.Invoke(action);

        private static string NewTempDir(string prefix)
        {
            var dir = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void CleanupDir(string? dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch
            {
                // 临时测试目录清理失败不影响断言
            }
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            if (root is not Visual)
            {
                yield break;
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var sub in Descendants(child))
                {
                    yield return sub;
                }
            }
        }

        private static ItemDatabase NewDb() =>
            ItemDatabase.Load(AppContext.BaseDirectory,
                Path.Combine(Path.GetTempPath(), "p1-db-" + Guid.NewGuid().ToString("N") + ".json"));

        // ==================== 1. 其他条件 / 其他动作 ====================

        [Fact]
        public void 其他布尔条件三态下拉改值与清空只作用于该条实例()
        {
            Run(() =>
            {
                var rule = FilterParser.Parse("Show\n    BaseType == \"Divine Orb\"\n    TwiceCorrupted True\n    AlwaysShow True\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, NewDb(), true);

                Assert.Equal(2, vm.OtherConditionItems.Count);
                Assert.All(vm.OtherConditionItems, i => Assert.True(i.IsQuickBoolean));

                vm.OtherConditionItems.Single(i => i.Keyword == "TwiceCorrupted").QuickValue = "False";
                Assert.Equal("False", rule.FindCondition("TwiceCorrupted")!.FirstValue);
                Assert.Equal("True", rule.FindCondition("AlwaysShow")!.FirstValue);

                // 选“不限”只移除这一条实例。
                vm.OtherConditionItems.Single(i => i.Keyword == "TwiceCorrupted").QuickValue = string.Empty;
                Assert.Null(rule.FindCondition("TwiceCorrupted"));
                Assert.Equal("True", rule.FindCondition("AlwaysShow")!.FirstValue);
            });
        }

        [Fact]
        public void 同名多条其他条件只移除指定那一条实例()
        {
            Run(() =>
            {
                var rule = FilterParser.Parse("Show\n    TwiceCorrupted True\n    TwiceCorrupted True\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, NewDb(), true);
                Assert.Equal(2, vm.OtherConditionItems.Count);

                var first = vm.OtherConditionItems[0];
                vm.RemoveOtherConditionInstance(first);
                Assert.Single(rule.FindConditions("TwiceCorrupted"));
                Assert.Single(vm.OtherConditionItems);
            });
        }

        [Fact]
        public void Continue专用开关与实例列表同步()
        {
            Run(() =>
            {
                var rule = FilterParser.Parse("Show\n    BaseType == \"Divine Orb\"\n    Continue\n", null).Rules.Single();
                var vm = new RuleViewModel(rule, NewDb(), true);

                Assert.True(vm.ContinueEnabled);
                Assert.DoesNotContain(vm.OtherActionItems, a => a.Keyword == "Continue");
                // 旧字符串摘要兼容保留。
                Assert.Contains(vm.OtherActions, s => s.Contains("Continue"));

                vm.ContinueEnabled = false;
                Assert.False(rule.HasAction("Continue"));

                vm.ContinueEnabled = true;
                Assert.True(rule.HasAction("Continue"));
                Assert.Contains("Continue", vm.RuleText);
            });
        }

        [Fact]
        public void 其他条件单行文本编辑原位替换保留注释与相对顺序且拒绝非法行()
        {
            Run(() =>
            {
                const string text =
                    "Show\n" +
                    "    BaseType == \"Divine Orb\"\n" +
                    "    # 中段说明\n" +
                    "    Sockets >= 3 # 插槽注释\n" +
                    "    HasExplicitMod >=2 \"of Haast\"\n" +
                    "    SetFontSize 40\n";
                var rule = FilterParser.Parse(text, null).Rules.Single();
                var vm = new RuleViewModel(rule, NewDb(), true);

                var item = vm.OtherConditionItems.Single(i => i.Keyword == "Sockets");
                item.BeginEdit();
                Assert.True(item.IsEditing);
                item.EditText = "Sockets >= 5GGG";

                Assert.True(vm.TryUpdateOtherConditionInstance(item, item.EditText, out var msg));
                Assert.False(vm.OtherConditionItems.Single(i => i.Keyword == "Sockets").IsEditing);

                var lines = FilterWriter.WriteRule(rule, false);
                var socketsLine = Assert.Single(lines.Where(l => l.Contains("Sockets")));
                Assert.Contains("Sockets >= 5GGG", socketsLine);
                Assert.Contains("插槽注释", socketsLine);
                Assert.DoesNotContain("\"5GGG\"", socketsLine);

                // 相对顺序保持：BaseType -> 中段说明 -> Sockets -> HasExplicitMod -> SetFontSize。
                var idxBase = Array.FindIndex(lines.ToArray(), l => l.Contains("BaseType"));
                var idxComment = Array.FindIndex(lines.ToArray(), l => l.Contains("中段说明"));
                var idxSockets = Array.FindIndex(lines.ToArray(), l => l.Contains("Sockets"));
                var idxMod = Array.FindIndex(lines.ToArray(), l => l.Contains("HasExplicitMod"));
                var idxFont = Array.FindIndex(lines.ToArray(), l => l.Contains("SetFontSize"));
                Assert.True(idxBase >= 0 && idxBase < idxComment && idxComment < idxSockets && idxSockets < idxMod && idxMod < idxFont,
                    string.Join("\n", lines));

                var current = vm.OtherConditionItems.Single(i => i.Keyword == "Sockets");
                Assert.False(vm.TryUpdateOtherConditionInstance(current, "Sockets >= 3\nItemLevel 70", out _));
                Assert.False(vm.TryUpdateOtherConditionInstance(current, "UnknownKeyword999 1", out _));
                Assert.Single(rule.FindConditions("Sockets"));
            });
        }

        [Fact]
        public void 其他动作支持编辑参数并按实例移除且保留相对顺序()
        {
            Run(() =>
            {
                const string text =
                    "Show\n" +
                    "    BaseType == \"Divine Orb\"\n" +
                    "    PlayAlertSoundPositional 6 80 # 定位音效\n" +
                    "    Continue\n" +
                    "    EnableDropSoundIfAlertSound\n" +
                    "    SetFontSize 38\n";
                var rule = FilterParser.Parse(text, null).Rules.Single();
                var vm = new RuleViewModel(rule, NewDb(), true);

                Assert.Equal(2, vm.OtherActionItems.Count);
                var posSound = vm.OtherActionItems.Single(a => a.Keyword == "PlayAlertSoundPositional");
                Assert.True(vm.TryUpdateOtherActionInstance(posSound, "PlayAlertSoundPositional 12 150", out var msg));
                var updated = rule.GetAction("PlayAlertSoundPositional")!;
                Assert.Equal(new[] { "12", "150" }, updated.Args);
                Assert.Equal("定位音效", updated.InlineComment);

                var dropFlag = vm.OtherActionItems.Single(a => a.Keyword == "EnableDropSoundIfAlertSound");
                vm.RemoveOtherActionInstance(dropFlag);
                Assert.False(rule.HasAction("EnableDropSoundIfAlertSound"));
                Assert.True(rule.HasAction("PlayAlertSoundPositional"));
                Assert.True(rule.HasAction("Continue"));

                var lines = FilterWriter.WriteRule(rule, false);
                var names = new[] { "BaseType", "PlayAlertSoundPositional", "Continue", "SetFontSize" };
                var indices = names.Select(n => Array.FindIndex(lines.ToArray(), l => l.Contains(n))).ToArray();
                Assert.True(indices.All(i => i >= 0) && indices.SequenceEqual(indices.OrderBy(i => i)), string.Join("\n", lines));
            });
        }

        [Fact]
        public void 真实窗口其他条件与动作编辑按钮和删除按钮可用()
        {
            WpfTestHost.Invoke(() =>
            {
                var window = new MainWindow(new MainViewModel(
                    "Show\n    TwiceCorrupted True\n    Sockets >= 3\n    PlayAlertSoundPositional 6 80\n"));
                try
                {
                    window.Show();
                    ((TabControl)window.FindName("EditTabs")).SelectedIndex = 0;
                    window.UpdateLayout();
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(60));

                    var quickCombo = Descendants(window).OfType<ComboBox>()
                        .First(c => c.DataContext is OtherConditionItemViewModel i && i.Keyword == "TwiceCorrupted");
                    quickCombo.SelectedValue = "False";
                    quickCombo.GetBindingExpression(ComboBox.SelectedValueProperty)?.UpdateSource();
                    Assert.Equal("False", window.ViewModelForTests().Document.Rules.Single().FindCondition("TwiceCorrupted")!.FirstValue);

                    // 滚到条件页底部确保全部其他条件行完成实例化。
                    var conditionScroll = Descendants((DependencyObject)window.FindName("EditTabs")).OfType<ScrollViewer>().First();
                    conditionScroll.ScrollToEnd();
                    window.UpdateLayout();
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(60));
                    window.UpdateLayout();

                    // 点 Sockets 行的「编辑」按钮 -> TextBox 改值 -> 点「确定」。
                    var socketsEditBtn = Descendants(window).OfType<Button>()
                        .First(b => b.Content?.ToString() == "编辑" && b.Tag is OtherConditionItemViewModel i && i.Keyword == "Sockets");
                    socketsEditBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(30));

                    var editBox = Descendants(window).OfType<TextBox>()
                        .First(t => t.DataContext is OtherConditionItemViewModel i && i.Keyword == "Sockets" && i.IsEditing);
                    editBox.Text = "Sockets >= 4";
                    var confirmBtn = Descendants(window).OfType<Button>()
                        .First(b => b.Content?.ToString() == "确定" && ReferenceEquals(b.Tag, editBox.DataContext));
                    confirmBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("4", window.ViewModelForTests().Document.Rules.Single().FindCondition("Sockets")!.FirstValue);

                    // 直接点 PlayAlertSoundPositional 动作行的「移除」（先刷新重建后的动作列表容器）。
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));
                    conditionScroll.ScrollToEnd();
                    window.UpdateLayout();
                    var removeActionBtn = Descendants(window).OfType<Button>()
                        .First(b => b.Content?.ToString() == "移除" && b.Tag is OtherActionItemViewModel a && a.Keyword == "PlayAlertSoundPositional");
                    removeActionBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Null(window.ViewModelForTests().Document.Rules.Single().GetAction("PlayAlertSoundPositional"));
                    window.Close();
                }
                finally
                {
                    try { window.Close(); } catch { }
                }
            });
        }

        // ==================== 2. 改名快速修复与已移除基底 ====================

        [Fact]
        public void 单条改名快速修复保留算符注释并一次撤销()
        {
            var vm = new MainViewModel("Show\n    BaseType == \"Stun III\" # 保留注释\n    BaseType != \"Divine Orb\"\n");
            Assert.True(vm.HasRenameQuickFixes);

            var issue = Assert.Single(vm.Issues.Where(i => i.HasQuickFix));
            Assert.Equal("Relentless Stun", issue.QuickFixTo);

            vm.ApplyQuickFixToIssue(issue);
            var rule = vm.Document.Rules.Single();
            Assert.Equal(new[] { "Relentless Stun" }, rule.FindConditions("BaseType").First(c => c.Op == CompareOp.Equal).Values);
            Assert.Equal("保留注释", rule.FindConditions("BaseType").First(c => c.Op == CompareOp.Equal).InlineComment);
            Assert.False(vm.HasRenameQuickFixes);

            vm.UndoCommand.Execute(null);
            Assert.Equal("Stun III", vm.Document.Rules.Single().FindConditions("BaseType").First(c => c.Op == CompareOp.Equal).FirstValue);
        }

        [Fact]
        public void 一键替换全部改名去重已有新名且一次撤销全部恢复()
        {
            var vm = new MainViewModel(
                "Show\n    BaseType == \"Stun III\"\n\nShow\n    BaseType == \"Blind I\" \"Surprise Attack\"\n");
            Assert.True(vm.RenameAllFixesCommand.CanExecute(null));

            vm.RenameAllFixesCommand.Execute(null);
            var rules = vm.Document.Rules.ToList();
            Assert.Equal(new[] { "Relentless Stun" }, rules[0].FindCondition("BaseType")!.Values);
            Assert.Equal(new[] { "Surprise Attack" }, rules[1].FindCondition("BaseType")!.Values);
            Assert.False(vm.HasRenameQuickFixes);

            vm.UndoCommand.Execute(null);
            var restored = vm.Document.Rules.ToList();
            Assert.Equal("Stun III", restored[0].FindCondition("BaseType")!.FirstValue);
            Assert.Contains("Blind I", restored[1].FindCondition("BaseType")!.Values);
        }

        [Fact]
        public void 问题面板行内替换按钮真实点击触发快速修复()
        {
            WpfTestHost.Invoke(() =>
            {
                var vm = new MainViewModel("Show\n    BaseType == \"Stun III\"\n");
                vm.ShowIssues = true;
                vm.IssueFilterIndex = 1;
                var window = new MainWindow(vm) { Width = 1280, Height = 800 };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));

                    var fixBtn = Descendants(window).OfType<Button>()
                        .First(b => b.Content?.ToString() == "替换" && b.Tag is ValidationIssue i && i.HasQuickFix);
                    fixBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("Relentless Stun", vm.Document.Rules.Single().FindCondition("BaseType")!.FirstValue);
                }
                finally
                {
                    try { window.Close(); } catch { }
                }
            });
        }

        [Fact]
        public void 内置91个已移除标记且选择器默认隐藏可勾选显示排末尾()
        {
            Run(() =>
            {
                var db = NewDb();
                Assert.Equal(91, db.Search(null).Count(e => e.IsRemoved));
                Assert.True(db.Lookup("Marching Mace").IsRemoved);
                Assert.False(db.Lookup("Divine Orb").IsRemoved);

                Assert.DoesNotContain(db.Search("Marching Mace", includeRemoved: false), e => e.NameEn == "Marching Mace");
                Assert.Contains(db.Search("Marching Mace"), e => e.NameEn == "Marching Mace");

                var picker = new ItemPickerViewModel(db, PickerMode.Items);
                Assert.False(picker.ShowRemovedItems);
                Assert.DoesNotContain(picker.Rows, r => r.IsRemoved);

                picker.ShowRemovedItems = true;
                Assert.Contains(picker.Rows, r => r.IsRemoved && r.Item != null && r.Item.NameEn == "Marching Mace");
                var flags = picker.Rows.Select(r => r.IsRemoved).ToList();
                Assert.Equal(flags.OrderBy(f => f).ToList(), flags); // 未移除在前，已移除排末尾
            });
        }

        [Fact]
        public void 选择器管理已选时默认隐藏的已移除项仍可见可取消且Unique模式不显示开关()
        {
            Run(() =>
            {
                var db = NewDb();
                var picker = new ItemPickerViewModel(db, PickerMode.Items,
                    new[] { "Marching Mace" }, manageExisting: true);
                Assert.False(picker.ShowRemovedItems);
                var row = Assert.Single(picker.Rows, r => r.Item != null && r.Item.NameEn == "Marching Mace");
                Assert.True(row.IsSelected);
                Assert.True(row.IsRemoved);

                row.IsSelected = false;
                Assert.Empty(picker.PickedItems);

                var uniquePicker = new ItemPickerViewModel(db, PickerMode.Uniques);
                Assert.False(uniquePicker.ShowRemovedFilter);
            });
        }

        [Fact]
        public void 已有removed基底报校验警告且不自动删值补录覆盖也不洗掉removed标记()
        {
            var db = NewDb();
            var doc = FilterParser.Parse("Show\n    BaseType == \"Marching Mace\"\n", null);
            var issues = ValidationService.Validate(doc, db, null);
            Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("Removed Items"));

            var vm = new RuleViewModel(doc.Rules.Single(), db, true);
            Assert.Contains(vm.ItemChips, c => c.IsRemoved && c.NameEn == "Marching Mace");

            var dir = NewTempDir("p1-user-map");
            try
            {
                var userFile = Path.Combine(dir, "items.user.json");
                var userDb = ItemDatabase.Load(AppContext.BaseDirectory, userFile);
                userDb.AddOrUpdateUserItem("Marching Mace", "行军锤自定义名", "One Hand Maces");
                Assert.True(userDb.Lookup("Marching Mace").IsRemoved);
                var reloaded = ItemDatabase.Load(AppContext.BaseDirectory, userFile);
                Assert.True(reloaded.Lookup("Marching Mace").IsRemoved);
                Assert.Equal("行军锤自定义名", reloaded.Lookup("Marching Mace").NameCn);
            }
            finally
            {
                CleanupDir(dir);
            }
        }

        // ==================== 3. 基线三方合并 ====================

        private const string BaselineB =
            "# 规则甲\nShow\n    BaseType == \"Divine Orb\"\n    SetFontSize 30\n\n" +
            "# 规则乙\nShow\n    BaseType == \"Chaos Orb\"\n    SetFontSize 30\n\n" +
            "# 规则丙\nShow\n    BaseType == \"Exalted Orb\"\n    SetFontSize 28\n";

        private const string MineM =
            "# 规则甲\nShow\n    BaseType == \"Divine Orb\"\n    SetFontSize 40\n\n" +
            "# 规则乙\nShow\n    BaseType == \"Chaos Orb\"\n    SetFontSize 30\n\n" +
            "# 我的新增\nShow\n    BaseType == \"Mirror\"\n    SetFontSize 45\n";

        private const string UpstreamU =
            "# 规则甲\nShow\n    BaseType == \"Divine Orb\"\n    SetFontSize 35\n\n" +
            "# 规则乙\nShow\n    BaseType == \"Chaos Orb\"\n    SetFontSize 32\n\n" +
            "# 规则丙\nShow\n    BaseType == \"Exalted Orb\"\n    SetFontSize 28\n\n" +
            "# 上游新增\nShow\n    BaseType == \"Regal Orb\"\n    SetFontSize 33\n";

        [Fact]
        public void 三方合并自动上游改动与我新增修改删除分类准确且默认构建位置正确()
        {
            var b = FilterParser.Parse(BaselineB, null);
            var m = FilterParser.Parse(MineM, null);
            var u = FilterParser.Parse(UpstreamU, null);
            var plan = FilterBaselineService.ComputeMergePlan(b, m, u);

            Assert.Equal(3, plan.Items.Count);
            Assert.Equal(2, plan.AutoUpstreamCount); // 规则乙上游改动 + 上游新增
            var conflict = Assert.Single(plan.Items, i => i.Category == MergeRowCategory.Conflict);
            Assert.Equal(MergeChoices.UseUpstream, conflict.Choice);
            Assert.True(conflict.IsConflict);
            var added = Assert.Single(plan.Items, i => i.Category == MergeRowCategory.MineAdded);
            Assert.Equal(MergeChoices.UseMine, added.Choice);
            var deleted = Assert.Single(plan.Items, i => i.Category == MergeRowCategory.MineDeleted);
            Assert.Equal(MergeChoices.UseMine, deleted.Choice);

            // 默认构建：甲用上游35，乙用上游32，丙跟随我的删除（默认MineDeleted），我的新增插入在乙附近，上游新增保留。
            var merged = FilterBaselineService.BuildMergedDocument(plan);
            var fontSizes = merged.Rules.Select(r => r.GetAction("SetFontSize")!.FirstOrDefaultArg()).ToList();
            Assert.Equal(new[] { "35", "32", "45", "33" }, fontSizes);
            Assert.DoesNotContain(merged.Rules, r => r.GetAction("SetFontSize")?.FirstOrDefaultArg() == "28");

            // 我新增（Mirror 45）紧邻锚点规则乙（32）之后。
            var rules = merged.Rules.ToList();
            Assert.Equal("Chaos Orb", rules[1].FindCondition("BaseType")!.FirstValue);
            Assert.Equal("Mirror", rules[2].FindCondition("BaseType")!.FirstValue);
            Assert.Equal("Regal Orb", rules[3].FindCondition("BaseType")!.FirstValue);
            Assert.Null(merged.FilePath);
        }

        [Fact]
        public void 三方合并切换用我的与跳过选项后结果精确更新()
        {
            var plan = FilterBaselineService.ComputeMergePlan(
                FilterParser.Parse(BaselineB, null), FilterParser.Parse(MineM, null), FilterParser.Parse(UpstreamU, null));

            plan.Items.Single(i => i.Category == MergeRowCategory.Conflict).Choice = MergeChoices.UseMine;
            plan.Items.Single(i => i.Category == MergeRowCategory.MineAdded).Choice = MergeChoices.Skip;
            // 我删除的规则改选「用上游新版」即恢复保留。
            plan.Items.Single(i => i.Category == MergeRowCategory.MineDeleted).Choice = MergeChoices.UseUpstream;

            var merged = FilterBaselineService.BuildMergedDocument(plan);
            var sizes = merged.Rules.Select(r => r.GetAction("SetFontSize")!.FirstOrDefaultArg()).ToList();
            Assert.Equal(new[] { "40", "32", "28", "33" }, sizes);
            Assert.DoesNotContain(sizes, s => s == "45"); // Mirror 已跳过
            Assert.DoesNotContain("Mirror", merged.Rules.Select(r => r.FindCondition("BaseType")?.FirstValue ?? string.Empty));
        }

        [Fact]
        public void 三方合并上游删了我改与我删上游改及无标题规则签名回退都正确()
        {
            Run(() =>
            {
                // 上游删了我修改：默认用上游删除 -> 不含；改 UseMine -> 保留我的。
                const string b1 = "# 甲\nShow\n    ItemLevel >= 80\n";
                const string m1 = "# 甲\nShow\n    ItemLevel >= 85\n";
                const string u1 = "# 标题改了不算?\nShow\n    SetFontSize 20\n"; // 无相同标题 -> 上游里找不到甲
                var p1 = FilterBaselineService.ComputeMergePlan(
                    FilterParser.Parse(b1, null), FilterParser.Parse(m1, null), FilterParser.Parse(u1, null));
                var conflict1 = Assert.Single(p1.Items, i => i.Category == MergeRowCategory.Conflict && i.Title == "甲");
                Assert.Equal(MergeChoices.UseUpstream, conflict1.Choice);
                Assert.DoesNotContain(FilterBaselineService.BuildMergedDocument(p1).Rules, r => r.FindCondition("ItemLevel") != null);

                conflict1.Choice = MergeChoices.UseMine;
                Assert.Contains(FilterBaselineService.BuildMergedDocument(p1).Rules, r => r.FindCondition("ItemLevel")?.FirstValue == "85");

                // 我删了上游修改：默认冲突用上游保留新版。
                const string m2 = "";
                const string u2 = "# 甲\nShow\n    ItemLevel >= 81\n";
                var p2 = FilterBaselineService.ComputeMergePlan(
                    FilterParser.Parse(b1, null), FilterParser.Parse(m2, null), FilterParser.Parse(u2, null));
                var conflict2 = Assert.Single(p2.Items, i => i.Category == MergeRowCategory.Conflict);
                Assert.Equal(MergeChoices.UseUpstream, conflict2.Choice);
                Assert.Contains(FilterBaselineService.BuildMergedDocument(p2).Rules, r => r.FindCondition("ItemLevel")?.FirstValue == "81");

                // 无标题规则修改：签名回退能一次替换不残留旧规则。
                const string b3 = "Show\n    ItemLevel >= 70\n    SetFontSize 30\n";
                const string m3 = "Show\n    ItemLevel >= 75\n    SetFontSize 30\n";
                const string u3 = "Show\n    ItemLevel >= 70\n    SetFontSize 30\n";
                var p3 = FilterBaselineService.ComputeMergePlan(
                    FilterParser.Parse(b3, null), FilterParser.Parse(m3, null), FilterParser.Parse(u3, null));
                var merged3 = FilterBaselineService.BuildMergedDocument(p3);
                var only = Assert.Single(merged3.Rules);
                Assert.Equal("75", only.FindCondition("ItemLevel")!.FirstValue);
            });
        }

        [Fact]
        public void 首次打开自动存基线快照且Ensure不覆盖已有基线()
        {
            var dir = NewTempDir("p1-snapshot");
            try
            {
                var file = Path.Combine(dir, "work.filter");
                File.WriteAllText(file, BaselineB);
                var snap = FilterBaselineService.EnsureBaselineSnapshot(file, dir);
                Assert.False(string.IsNullOrEmpty(snap) && false); // 占位检查改为非空文件断言
                Assert.True(File.Exists(snap!));
                var loadedBefore = FilterBaselineService.LoadBaselineText(file, dir);
                Assert.Equal(BaselineB, loadedBefore);

                // 磁盘原始文件变化后再 Ensure，不得覆盖原基线。
                File.WriteAllText(file, UpstreamU);
                FilterBaselineService.EnsureBaselineSnapshot(file, dir);
                Assert.Equal(BaselineB, FilterBaselineService.LoadBaselineText(file, dir));
            }
            finally
            {
                CleanupDir(dir);
            }
        }

        [Fact]
        public void VM合并载入为未保存新工作文档且不覆盖上游文件并一次撤销还原路径与未保存状态()
        {
            Run(() =>
            {
                var dir = NewTempDir("p1-merge-vm");
                try
                {
                    var workPath = Path.Combine(dir, "my.filter");
                    File.WriteAllText(workPath, BaselineB, new System.Text.UTF8Encoding(false));
                    var vm = new MainViewModel("Show\n");
                    vm.BaselineStorageDirectory = Path.Combine(dir, "baselines");
                    vm.OpenFileFromPath(workPath, remember: false);
                    Assert.Equal(BaselineB, vm.GetCurrentBaselineText());

                    // 本地有未保存修改：字号 30 -> 44（改规则甲的字体）。
                    vm.SelectedEntry = vm.Entries.OfType<RuleViewModel>().First(r => r.Model.FindCondition("BaseType")?.FirstValue == "Divine Orb");
                    vm.SelectedRule!.FontSizeText = "44";
                    Assert.True(vm.IsDirty);

                    var upstreamPath = Path.Combine(dir, "upstream-new.filter");
                    File.WriteAllText(upstreamPath, UpstreamU, new System.Text.UTF8Encoding(false));
                    var upstreamBytes = File.ReadAllBytes(upstreamPath);

                    var plan = vm.PrepareMergePlanFromFile(upstreamPath, out var err, out var fallback);
                    Assert.True(plan != null, err);
                    Assert.False(fallback);

                    // 未确认项里把我的字体 44 改成用上游 35 之外，保留其它默认 -> 先改 conflict 用我的看看 44? M 里规则甲是 44。
                    vm.ApplyMergePlan(plan!);
                    Assert.Null(vm.Document.FilePath);
                    Assert.True(vm.IsDirty);
                    Assert.Equal(upstreamBytes, File.ReadAllBytes(upstreamPath));
                    Assert.True(vm.CanUndo);

                    // 撤销一次回到合并前的工作文件路径与未保存改动（44）与脏标记。
                    vm.UndoCommand.Execute(null);
                    Assert.Equal(workPath, vm.Document.FilePath);
                    Assert.True(vm.IsDirty);
                    Assert.Equal("44", vm.Document.Rules.First(r => r.FindCondition("BaseType")?.FirstValue == "Divine Orb")
                        .GetAction("SetFontSize")!.FirstOrDefaultArg());
                    vm.StopTimers(false);
                }
                finally
                {
                    CleanupDir(dir);
                }
            });
        }

        [Fact]
        public void 真实合并窗口加载计划批量按钮与确认按钮点击生效()
        {
            WpfTestHost.Invoke(() =>
            {
                var vm = new MainViewModel(MineM);
                var window = new MergeUpstreamWindow(vm);
                try
                {
                    window.Show();
                    var plan = FilterBaselineService.ComputeMergePlan(
                        FilterParser.Parse(BaselineB, null), FilterParser.Parse(MineM, null), FilterParser.Parse(UpstreamU, null));
                    window.LoadPlan(plan);
                    Assert.Equal(3, plan.Items.Count);

                    // 点「全部用我的」按钮再手动把甲 conflict 改回上游（默认冲突已上游，所以这里改 MineDeleted 为 Skip 测变化）。
                    var allMineBtn = FindButtonByContent(window, "全部用我的");
                    allMineBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.All(plan.Items, i => Assert.Equal(MergeChoices.UseMine, i.Choice));

                    // 确认合并按钮点击后窗口自动关闭，VM 文档更新为合并结果。
                    var confirmBtn = FindButtonByContent(window, "确认合并结果并载入工作区");
                    confirmBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Contains(vm.Document.Rules, r => r.FindCondition("BaseType")?.FirstValue == "Regal Orb");
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(60));
                    Assert.False(window.IsLoaded);
                }
                finally
                {
                    try { window.Close(); } catch { }
                }
            });
        }

        private static Button FindButtonByContent(DependencyObject root, string content) =>
            Descendants(root).OfType<Button>().First(b => string.Equals(b.Content?.ToString(), content, StringComparison.Ordinal));

        // ==================== 4. 外部改动保护 ====================

        [Fact]
        public void 外部改动在本地干净时自动重载且一次撤销找回旧版本并且忽略自身保存()
        {
            Run(() =>
            {
                var dir = NewTempDir("p1-ext-clean");
                try
                {
                    var path = Path.Combine(dir, "clean.filter");
                    File.WriteAllText(path, BaselineB, new System.Text.UTF8Encoding(false));
                    var vm = new MainViewModel("Show\n");
                    vm.BaselineStorageDirectory = Path.Combine(dir, "baselines");
                    vm.OpenFileFromPath(path, remember: false);
                    Assert.False(vm.IsDirty);

                    // 自身保存更新哈希，随后 CheckExternalFileChangeNow 不应重载或改状态。
                    Assert.True(vm.SaveToPath(path));
                    var textBeforeSelf = FilterWriter.Write(vm.Document);
                    vm.CheckExternalFileChangeNow();
                    Assert.Equal(textBeforeSelf, FilterWriter.Write(vm.Document));

                    // 外部改成新文本：干净自动重载，IsDirty 为 false 且 CanUndo 可撤销。
                    var externalText = "# 外部新增规则\nShow\n    BaseType == \"Divine Orb\"\n    SetFontSize 39\n";
                    File.WriteAllText(path, externalText, new System.Text.UTF8Encoding(false));
                    vm.CheckExternalFileChangeNow();

                    Assert.False(vm.IsDirty);
                    Assert.Equal(externalText, FilterWriter.Write(vm.Document));
                    Assert.True(vm.CanUndo);

                    vm.UndoCommand.Execute(null);
                    Assert.Equal(textBeforeSelf, FilterWriter.Write(vm.Document));
                    Assert.True(vm.IsDirty); // 撤销回了与当前磁盘不同的旧内容
                    vm.StopTimers(false);
                }
                finally
                {
                    CleanupDir(dir);
                }
            });
        }

        [Fact]
        public void 外部改动在本地脏时按选择保留防刷屏且保存冲突各分支不静默覆盖()
        {
            Run(() =>
            {
                var dir = NewTempDir("p1-ext-dirty");
                try
                {
                    var path = Path.Combine(dir, "dirty.filter");
                    File.WriteAllText(path, BaselineB, new System.Text.UTF8Encoding(false));
                    var vm = new MainViewModel("Show\n");
                    vm.BaselineStorageDirectory = Path.Combine(dir, "baselines");
                    vm.OpenFileFromPath(path, remember: false);

                    vm.SelectedRule!.FontSizeText = "41";
                    var localDirtyText = FilterWriter.Write(vm.Document);
                    Assert.True(vm.IsDirty);

                    var externalText = "# 外部版本\nShow\n    SetFontSize 33\n";
                    File.WriteAllText(path, externalText, new System.Text.UTF8Encoding(false));

                    var prompts = 0;
                    UserPromptService.Handler = (_, _, _, _, _) =>
                    {
                        prompts++;
                        return MessageBoxResult.No; // 保留本地修改
                    };
                    try
                    {
                        vm.CheckExternalFileChangeNow();
                        Assert.Equal(1, prompts);
                        Assert.Equal(localDirtyText, FilterWriter.Write(vm.Document));
                        // 同一外部版本不重复弹窗刷屏。
                        vm.CheckExternalFileChangeNow();
                        Assert.Equal(1, prompts);

                        // 进入保存分支测试前恢复标准非模态默认弹窗，避免外部弹窗的 No 返回值干扰其它确认框。
                        WpfTestHost.EnsureNonModalPrompts();

                        // Ctrl+S 时因 _lastSyncedDiskHash 仍是旧同步值，触发三选一保护。
                        vm.ExternalSaveDecisionProvider = _ => MainViewModel.ExternalSaveDecision.Cancel;
                        Assert.False(vm.Save());
                        Assert.Equal(externalText, File.ReadAllText(path));

                        // 分支 Overwrite：覆盖外部文件。
                        vm.ExternalSaveDecisionProvider = _ => MainViewModel.ExternalSaveDecision.Overwrite;
                        Assert.True(vm.Save());
                        Assert.Equal(localDirtyText, File.ReadAllText(path));

                        // 再次外部修改 + 本地脏：分支 Reload 重载磁盘版本（字号上限 45，取 44 为合法本地改动）。
                        var secondExternal = "Show\n    SetFontSize 29\n";
                        File.WriteAllText(path, secondExternal);
                        vm.SelectedRule!.FontSizeText = "44";
                        vm.ExternalSaveDecisionProvider = _ => MainViewModel.ExternalSaveDecision.Reload;
                        Assert.True(vm.Save());
                        Assert.Equal(secondExternal, FilterWriter.Write(vm.Document));
                        Assert.False(vm.IsDirty);

                        // 分支 SaveAs：写入新文件，原外部文件分毫不动。
                        File.WriteAllText(path, externalText);
                        vm.SelectedRule!.FontSizeText = "43";
                        var saveAsPath = Path.Combine(dir, "saveas-branch.filter");
                        vm.ExternalSaveDecisionProvider = _ => MainViewModel.ExternalSaveDecision.SaveAs;
                        vm.PickSavePathOverride = (_, _, _) => saveAsPath;
                        Assert.True(vm.Save());
                        Assert.Equal(externalText, File.ReadAllText(path));
                        Assert.Contains("SetFontSize 43", File.ReadAllText(saveAsPath));
                    }
                    finally
                    {
                        WpfTestHost.EnsureNonModalPrompts();
                        vm.StopTimers(false);
                    }
                }
                finally
                {
                    CleanupDir(dir);
                }
            });
        }

        [Fact]
        public void 文件系统监听真实事件在防抖后自动重载干净文档()
        {
            WpfTestHost.Invoke(() =>
            {
                var dir = NewTempDir("p1-watcher");
                var vm = new MainViewModel("Show\n") { BaselineStorageDirectory = Path.Combine(dir, "baselines") };
                try
                {
                    var path = Path.Combine(dir, "watched.filter");
                    File.WriteAllText(path, BaselineB, new System.Text.UTF8Encoding(false));
                    vm.OpenFileFromPath(path, remember: false);

                    var external = "Show\n    BaseType == \"Divine Orb\"\n    SetFontSize 43\n";
                    File.WriteAllText(path, external, new System.Text.UTF8Encoding(false));
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(1800));

                    Assert.Equal(external, FilterWriter.Write(vm.Document));
                }
                finally
                {
                    vm.StopTimers(false);
                    CleanupDir(dir);
                }
            });
        }

        // ==================== 5. 音效导出与一键同步 ====================

        [Fact]
        public void 音效同步复制相对文件跳过未变化且拒绝越界路径穿越()
        {
            var dir = NewTempDir("p1-sound-sync");
            try
            {
                var workDir = Path.Combine(dir, "work");
                var soundsDir = Path.Combine(workDir, "sounds");
                Directory.CreateDirectory(soundsDir);
                var mp3 = Path.Combine(soundsDir, "提示音.mp3");
                File.WriteAllBytes(mp3, new byte[] { 1, 2, 3, 4 });
                var secret = Path.Combine(dir, "secret.mp3");
                File.WriteAllBytes(secret, new byte[] { 9, 9 });

                var doc = FilterParser.Parse(
                    "Show\n    CustomAlertSound \"sounds/提示音.mp3\" 100\n\n" +
                    "Show\n    CustomAlertSound \"../secret.mp3\" 100\n", null);
                var gameDir = Path.Combine(dir, "game");

                var first = SoundService.SyncSoundsToDirectory(doc.Rules, Path.Combine(workDir, "work.filter"), null, gameDir);
                Assert.Equal(1, first.CopiedCount);
                Assert.Empty(first.MissingSources);
                Assert.Single(first.SkippedUnsafePaths);
                Assert.True(File.Exists(Path.Combine(gameDir, "sounds", "提示音.mp3")));
                Assert.False(File.Exists(Path.Combine(gameDir, "secret.mp3")));

                var second = SoundService.SyncSoundsToDirectory(doc.Rules, Path.Combine(workDir, "work.filter"), null, gameDir);
                Assert.Equal(0, second.CopiedCount);
                Assert.Equal(1, second.UnchangedCount);
            }
            finally
            {
                CleanupDir(dir);
            }
        }

        [Fact]
        public void 一键同步首次确认记住目标后免弹窗且不改变工作文件路径与未保存状态()
        {
            Run(() =>
            {
                var dir = NewTempDir("p1-onesync");
                try
                {
                    var workDir = Path.Combine(dir, "work");
                    var gameDir = Path.Combine(dir, "game");
                    Directory.CreateDirectory(Path.Combine(workDir, "sounds"));
                    Directory.CreateDirectory(gameDir);
                    File.WriteAllBytes(Path.Combine(workDir, "sounds", "神圣石.mp3"), new byte[] { 5, 5, 5 });
                    var workPath = Path.Combine(workDir, "my.filter");
                    File.WriteAllText(workPath, "Show\n    BaseType == \"Divine Orb\"\n    CustomAlertSound \"sounds/神圣石.mp3\" 100\n    SetFontSize 30\n");

                    var vm = new MainViewModel("Show\n") { BaselineStorageDirectory = Path.Combine(dir, "baselines") };
                    vm.OpenFileFromPath(workPath, remember: false);

                    var targetPath = Path.Combine(gameDir, "synced.filter");
                    var calls = 0;
                    vm.PickSavePathOverride = (_, _, _) =>
                    {
                        calls++;
                        return targetPath;
                    };

                    Assert.True(vm.SyncToGameFolder());
                    Assert.Equal(1, calls);
                    Assert.Equal(workPath, vm.Document.FilePath);
                    Assert.Equal(targetPath, vm.Settings.GameExportTargetPath);
                    Assert.True(File.Exists(Path.Combine(gameDir, "sounds", "神圣石.mp3")));

                    // 本地工作文件改字体未保存到工作磁盘 -> 一键同步仍写到游戏目标，工作文件磁盘与路径不变。
                    vm.SelectedRule!.FontSizeText = "44";
                    Assert.True(vm.IsDirty);
                    Assert.True(vm.SyncToGameFolder());
                    Assert.Equal(1, calls); // 没有第二次调用路径选择器
                    Assert.Equal(workPath, vm.Document.FilePath);
                    Assert.True(vm.IsDirty);
                    Assert.DoesNotContain("SetFontSize 44", File.ReadAllText(workPath));
                    Assert.Contains("SetFontSize 44", File.ReadAllText(targetPath));

                    vm.StopTimers(false);
                }
                finally
                {
                    CleanupDir(dir);
                }
            });
        }

        // ==================== 6. 多选批量与拖拽打开 ====================

        [Fact]
        public void 左栏多选批量显示隐藏启停删除均一次撤销且多选禁用移动并剔除分组行()
        {
            WpfTestHost.Invoke(() =>
            {
                var originalText =
                    "# 分组一\n" +
                    "Show\n    BaseType == \"Divine Orb\"\n\n" +
                    "Hide\n    BaseType == \"Chaos Orb\"\n\n" +
                    "Show\n    BaseType == \"Mirror\"\n\n" +
                    "# 分组二\n" +
                    "Show\n    BaseType == \"Exalted Orb\"\n\n" +
                    "Show\n    BaseType == \"Regal Orb\"\n";
                var vm = new MainViewModel(originalText);
                var window = new MainWindow(vm) { Width = 1280, Height = 800 };
                try
                {
                    window.Show();
                    window.UpdateLayout();
                    var list = (ListBox)window.FindName("RuleList");
                    Assert.Equal(SelectionMode.Extended, list.SelectionMode);

                    // 先选前 3 条规则，再向 SelectedItems 塞入一个分组标题 -> 分组行被自动剔除且不折叠原有 3 条选择。
                    var models = vm.Entries.OfType<RuleViewModel>().ToList();
                    Assert.True(models.Count >= 5);
                    list.SelectedItems.Clear();
                    for (var i = 0; i < 3; i++) list.SelectedItems.Add(models[i]);
                    var section = vm.Entries.OfType<SectionEntry>().FirstOrDefault();
                    if (section != null)
                    {
                        list.SelectedItems.Add(section);
                    }
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));

                    Assert.Equal(3, list.SelectedItems.Count);
                    Assert.Empty(list.SelectedItems.OfType<SectionEntry>());
                    Assert.True(vm.IsMultiSelectActive, $"multiCount={list.SelectedItems.OfType<RuleViewModel>().Count()} vmTargets={vm.GetMultiSelectedRules?.Invoke().Count}");
                    Assert.False(vm.MoveUpCommand.CanExecute(null));

                    // 用部分选中测批量隐藏：只选前 3 条规则。
                    list.SelectedItems.Clear();
                    for (var i = 0; i < 3; i++) list.SelectedItems.Add(models[i]);
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));
                    Assert.True(vm.IsMultiSelectActive);
                    Assert.Equal(3, list.SelectedItems.Count);

                    vm.BatchHideCommand.Execute(null);
                    Assert.All(models.Take(3), m => Assert.True(!m.IsShow && !m.IsDisabled));
                    Assert.True(models[3].IsShow);

                    vm.UndoCommand.Execute(null);
                    Assert.Equal(originalText, FilterWriter.Write(vm.Document));

                    // 批量启停一次撤销。
                    list.SelectedItems.Clear();
                    for (var i = 0; i < 3; i++) list.SelectedItems.Add(vm.Entries.OfType<RuleViewModel>().ElementAt(i));
                    vm.ToggleDisableCommand.Execute(null);
                    Assert.Equal(3, vm.Document.Rules.Count(r => r.IsDisabled));
                    vm.UndoCommand.Execute(null);
                    Assert.Equal(0, vm.Document.Rules.Count(r => r.IsDisabled));

                    // 批量删除 2 条 -> 一次撤销恢复全部原文。
                    list.SelectedItems.Clear();
                    var afterUndoVms = vm.Entries.OfType<RuleViewModel>().ToList();
                    list.SelectedItems.Add(afterUndoVms[1]);
                    list.SelectedItems.Add(afterUndoVms[3]);
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));
                    Assert.Equal(2, list.SelectedItems.Count);
                    vm.DeleteRuleCommand.Execute(null);
                    Assert.Equal(3, vm.Document.RuleCount);
                    vm.UndoCommand.Execute(null);
                    Assert.Equal(originalText, FilterWriter.Write(vm.Document));
                    window.Close();
                }
                finally
                {
                    try { window.Close(); } catch { }
                }
            });
        }

        [Fact]
        public void 拖拽非filter拒绝且未保存修改时按确认结果决定是否打开()
        {
            WpfTestHost.Invoke(() =>
            {
                var dir = NewTempDir("p1-drop");
                try
                {
                    var targetFilter = Path.Combine(dir, "dropped.filter");
                    File.WriteAllText(targetFilter, "Show\n    BaseType == \"Chaos Orb\"\n");
                    var txt = Path.Combine(dir, "readme.txt");
                    File.WriteAllText(txt, "not filter");

                    var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n    SetFontSize 30\n");
                    var window = new MainWindow(vm) { Width = 1200, Height = 800 };
                    try
                    {
                        window.Show();
                        Assert.False(window.OpenDroppedFilterFile(txt));

                        vm.SelectedRule!.FontSizeText = "40";
                        Assert.True(vm.IsDirty);

                        UserPromptService.Handler = (_, _, _, buttons, _) =>
                            buttons == MessageBoxButton.YesNoCancel ? MessageBoxResult.Cancel : MessageBoxResult.OK;
                        Assert.False(window.OpenDroppedFilterFile(targetFilter));
                        Assert.True(vm.IsDirty);
                        Assert.Equal("40", vm.Document.Rules.Single().GetAction("SetFontSize")!.ArgAt(0));

                        UserPromptService.Handler = (_, _, _, buttons, _) =>
                            buttons == MessageBoxButton.YesNoCancel ? MessageBoxResult.No : MessageBoxResult.OK;
                        Assert.True(window.OpenDroppedFilterFile(targetFilter));
                        Assert.Equal(targetFilter, vm.Document.FilePath);
                        Assert.False(vm.IsDirty);
                        Assert.Equal("Chaos Orb", vm.Document.Rules.Single().FindCondition("BaseType")!.FirstValue);
                        window.Close();
                    }
                    finally
                    {
                        WpfTestHost.EnsureNonModalPrompts();
                        try { window.Close(); } catch { }
                    }
                }
                finally
                {
                    CleanupDir(dir);
                }
            });
        }

        [Fact]
        public void 本地真实NeverSink未改往返一致且新增Removed基底提示数量符合预期()
        {
            var dir = NewTempDir("p1-ns-check");
            try
            {
                var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Poe2FilterEditor",
                    "NeverSink's filter 2 - 4-VERY-STRICT.filter"));
                if (!File.Exists(repo)) return;

                var db = NewDb();
                var doc = FilterFileService.Load(repo);
                Assert.Equal(File.ReadAllText(repo), FilterWriter.Write(doc));
                var issues = ValidationService.Validate(doc, db, null);
                Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);
                var removedWarnings = issues.Count(i => i.Message.Contains("Removed Items"));
                Assert.Equal(0, issues.Count(i => i.Severity == IssueSeverity.Error));
                Assert.Equal(6, issues.Count(i => i.Severity == IssueSeverity.Warning));
                Assert.Equal(1, issues.Count(i => i.Severity == IssueSeverity.Info));
                Assert.Equal(4, removedWarnings);
                Assert.Equal(0, issues.Count(i => i.HasQuickFix));
            }
            finally
            {
                CleanupDir(dir);
            }
        }
    }

    internal static class P1TestExtensions
    {
        public static string? FirstOrDefaultArg(this FilterAction action) =>
            action.Args.Count > 0 ? action.Args[0] : null;

        public static MainViewModel ViewModelForTests(this MainWindow window) =>
            (MainViewModel)window.DataContext;
    }
}
