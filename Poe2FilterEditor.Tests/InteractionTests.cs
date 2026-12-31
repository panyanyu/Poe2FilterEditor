using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;
using Poe2FilterEditor.Views;

namespace Poe2FilterEditor.Tests
{
    /// <summary>使用真实 MainWindow + TextBox 绑定与 Dispatcher 的交互测试（不依赖外部自动化工具或人工点击）。</summary>
    public class InteractionTests
    {
        static InteractionTests() => WpfTestHost.EnsureNonModalPrompts();

        private static void CloseWindowQuietly(Window? window)
        {
            if (window == null || !window.IsLoaded)
            {
                return;
            }

            try
            {
                WpfTestHost.EnsureNonModalPrompts();
                window.Close();
            }
            catch
            {
                // 清理阶段不覆盖测试主断言
            }
        }

        private static TextBox FindTextBoxByPath(DependencyObject root, string bindingPath) =>
            Descendants(root).OfType<TextBox>().First(t =>
            {
                var path = t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path?.Path;
                return string.Equals(path, bindingPath, StringComparison.Ordinal);
            });

        private static TextBox FindNumericTextBox(DependencyObject root, string keyword) =>
            Descendants(root).OfType<TextBox>().First(t =>
                t.DataContext is NumericConditionViewModel n
                && n.Keyword == keyword
                && string.Equals(t.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path?.Path,
                    "ValueText", StringComparison.Ordinal));

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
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

        [Fact]
        public void Delay数值输入在保存时被强制提交且撤销回到已保存内容()
        {
            WpfTestHost.Invoke(() =>
            {
                var path = Path.Combine(Path.GetTempPath(), "poe2-ui-delay-" + Guid.NewGuid().ToString("N") + ".filter");
                try
                {
                    var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n    ItemLevel >= 70\n");
                    Assert.True(vm.SaveToPath(path));
                    var window = new MainWindow(vm) { Width = 1280, Height = 800 };
                    window.Show();

                    var tabs = (TabControl)window.FindName("EditTabs");
                    tabs.SelectedIndex = 0;
                    window.UpdateLayout();

                    var box = FindNumericTextBox(window, "ItemLevel");
                    box.Focus();
                    box.Text = "88";
                    // Delay=220ms 尚未到期，模型此刻仍是 70
                    Assert.Equal("70", vm.Document.Rules.Single().FindCondition("ItemLevel")!.FirstValue);

                    // 模拟 Ctrl+S（Save 内部先 PrepareForDocumentAction 提交所有 Delay 绑定）
                    Assert.True(vm.Save());
                    Assert.False(vm.IsDirty);
                    Assert.Contains("ItemLevel >= 88", File.ReadAllText(path));

                    // 再输入一个延迟值然后立刻撤销：应先提交再回退，净效果是回到已保存的 88
                    box.Text = "99";
                    vm.UndoCommand.Execute(null);
                    Assert.Contains("ItemLevel >= 88", FilterWriter.Write(vm.Document));
                    Assert.False(vm.IsDirty);

                    window.Close();
                    Assert.True(File.Exists(path));
                }
                finally
                {
                    // try 块里已关闭时 IsLoaded 为 false，不会重复关闭；异常时兜底关闭避免后续测试卡死。
                    var openWindows = Application.Current?.Windows.OfType<Window>().ToList() ?? new System.Collections.Generic.List<Window>();
                    foreach (var w in openWindows)
                    {
                        CloseWindowQuietly(w);
                    }

                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
                }
            });
        }

        [Fact]
        public void LostFocus音效路径输入在保存时同样被提交()
        {
            WpfTestHost.Invoke(() =>
            {
                var path = Path.Combine(Path.GetTempPath(), "poe2-ui-sound-" + Guid.NewGuid().ToString("N") + ".filter");
                try
                {
                    var vm = new MainViewModel("Show\n    BaseType == \"Divine Orb\"\n    CustomAlertSound \"sounds/old.mp3\" 100\n");
                    Assert.True(vm.SaveToPath(path));
                    var window = new MainWindow(vm) { Width = 1280, Height = 800 };
                    window.Show();

                    ((TabControl)window.FindName("EditTabs")).SelectedIndex = 2;
                    window.UpdateLayout();
                    var soundBox = FindTextBoxByPath(window, "SoundPath");
                    soundBox.Text = "sounds/final_name.mp3";
                    Assert.Equal("sounds/old.mp3", vm.SelectedRule!.Model.GetAction("CustomAlertSound")!.ArgAt(0));

                    Assert.True(vm.Save());
                    Assert.Contains("sounds/final_name.mp3", File.ReadAllText(path));
                    Assert.False(vm.IsDirty);
                    window.Close();
                }
                finally
                {
                    // try 块里已关闭时 IsLoaded 为 false，不会重复关闭；异常时兜底关闭避免后续测试卡死。
                    var openWindows = Application.Current?.Windows.OfType<Window>().ToList() ?? new System.Collections.Generic.List<Window>();
                    foreach (var w in openWindows)
                    {
                        CloseWindowQuietly(w);
                    }

                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
                }
            });
        }

        [Fact]
        public void 编辑后预览块原位更新且选中与行号稳定()
        {
            WpfTestHost.Invoke(() =>
            {
                try
                {
                    var vm = new MainViewModel("Show\n    ItemLevel >= 70\n");
                    var window = new MainWindow(vm) { Width = 1280, Height = 800 };
                    window.Show();
                    window.UpdateLayout();

                    var firstBlock = vm.PreviewBlocks.First(b => b.IsRule);
                    vm.SelectedBlock = firstBlock;
                    vm.SelectedRule!.Numerics.Single(n => n.Keyword == "ItemLevel").ValueText = "77";

                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(300));

                    Assert.Same(firstBlock, vm.PreviewBlocks.First(b => b.IsRule));
                    Assert.Same(firstBlock, vm.SelectedBlock);
                    Assert.Equal(1, vm.Document.Rules.Single().LineNumber);
                    Assert.False(string.IsNullOrWhiteSpace(vm.PreviewText));
                    window.Close();
                }
                finally
                {
                    foreach (var w in Application.Current?.Windows.OfType<Window>().ToList() ?? new System.Collections.Generic.List<Window>())
                    {
                        CloseWindowQuietly(w);
                    }
                }
            });
        }

        [Fact]
        public void 取色器非法HEX或通道回车与确认均不关闭且不覆盖选中色()
        {
            WpfTestHost.Invoke(() =>
            {
                var picker = new ColorPickerWindow("测试颜色", new FilterColor(10, 20, 30, 255));
                var hexBox = (TextBox)picker.FindName("HexBox");

                hexBox.Text = "#ZZZZZZ";
                Assert.False(picker.TryApplyHexInput());
                Assert.False(picker.TryConfirm(out var hexError));
                Assert.False(string.IsNullOrWhiteSpace(hexError));
                Assert.Equal(new FilterColor(10, 20, 30, 255), picker.SelectedColor);

                hexBox.Text = "#FF7800";
                Assert.True(picker.TryApplyHexInput());
                Assert.Equal((byte)255, picker.SelectedColor.R);
                Assert.Equal((byte)120, picker.SelectedColor.G);
                Assert.Equal((byte)0, picker.SelectedColor.B);

                var rBox = (TextBox)picker.FindName("RValue");
                rBox.Text = "999";
                Assert.False(picker.TryConfirm(out var channelError));
                Assert.False(string.IsNullOrWhiteSpace(channelError));

                // 模拟用户输入合法 HEX 后直接点确定：旧通道值不会覆盖 HEX
                var picker2 = new ColorPickerWindow("测试2", new FilterColor(0, 50, 0, 255));
                ((TextBox)picker2.FindName("HexBox")).Text = "#112233";
                Assert.True(picker2.TryConfirm(out _));
                Assert.Equal(new FilterColor(0x11, 0x22, 0x33, 255), picker2.SelectedColor);
            });
        }

        [Fact]
        public void 隔离环境变量下冒烟进程不改写真实AppData设置()
        {
            var realSettings = SettingsService.SettingsFile;
            var realBytes = File.Exists(realSettings) ? File.ReadAllBytes(realSettings) : null;
            var realLastWrite = File.Exists(realSettings) ? File.GetLastWriteTimeUtc(realSettings) : DateTime.MinValue;
            var logPath = Path.Combine(Path.GetTempPath(), "poe2-smoke-test-" + Guid.NewGuid().ToString("N") + ".txt");

            try
            {
                var exePath = Path.Combine(AppContext.BaseDirectory, "Poe2FilterEditor.exe");
                Assert.True(File.Exists(exePath), $"找不到被测程序：{exePath}");
                var psi = new System.Diagnostics.ProcessStartInfo(exePath, "--ui-smoke")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.Environment["POE2_UI_SMOKE_LOG"] = logPath;

                using var process = System.Diagnostics.Process.Start(psi)!;
                Assert.True(process.WaitForExit(30_000), "UI 冒烟进程超时未退出");
                Assert.Equal(0, process.ExitCode);
                Assert.True(File.Exists(logPath));
                var log = File.ReadAllText(logPath, Encoding.UTF8);
                Assert.StartsWith("UI-SMOKE-OK", log);
                Assert.Contains("isolated=True", log);

                if (realBytes != null)
                {
                    Assert.True(File.Exists(realSettings));
                    Assert.Equal(realLastWrite, File.GetLastWriteTimeUtc(realSettings));
                    Assert.Equal(realBytes, File.ReadAllBytes(realSettings));
                }
            }
            finally
            {
                if (File.Exists(logPath))
                {
                    File.Delete(logPath);
                }
            }
        }

        [Fact]
        public void 真实窗口稀有度多选勾选与物品分组移除按钮只改目标组()
        {
            WpfTestHost.Invoke(() =>
            {
                Window? window = null;
                try
                {
                    var vm = new MainViewModel("Show\n    Rarity Normal Magic\n    BaseType == \"Divine Orb\"\n    BaseType != \"Mirror\"\n");
                    window = new MainWindow(vm) { Width = 1280, Height = 800 };
                    window.Show();
                    ((TabControl)window.FindName("EditTabs")).SelectedIndex = 0;
                    window.UpdateLayout();
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));

                    var rarityBoxes = Descendants(window).OfType<CheckBox>()
                        .Where(c => c.DataContext is RarityToggleViewModel).ToList();
                    Assert.Equal(4, rarityBoxes.Count);
                    Assert.True(rarityBoxes.Single(c => ((RarityToggleViewModel)c.DataContext!).Value == "Normal").IsChecked);
                    Assert.True(rarityBoxes.Single(c => ((RarityToggleViewModel)c.DataContext!).Value == "Magic").IsChecked);

                    var rarityOpCombo = Descendants(window).OfType<ComboBox>()
                        .First(c => c.DataContext is RarityGroupViewModel);
                    Assert.Equal("Implicit", rarityOpCombo.SelectedValue);

                    rarityBoxes.Single(c => ((RarityToggleViewModel)c.DataContext!).Value == "Rare").IsChecked = true;
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));
                    Assert.Equal(new[] { "Normal", "Magic", "Rare" },
                        vm.Document.Rules.Single().FindCondition("Rarity")!.Values);

                    var baseGroups = Descendants(window).OfType<ComboBox>()
                        .Where(c => c.DataContext is ConditionChipGroupViewModel g && g.Keyword == "BaseType")
                        .Select(c => (ConditionChipGroupViewModel)c.DataContext!)
                        .ToList();
                    Assert.Equal(2, vm.SelectedRule!.BaseTypeGroups.Count);
                    Assert.Contains(baseGroups, g => g.Op == CompareOp.Equal);
                    Assert.Contains(baseGroups, g => g.Op == CompareOp.NotEqual);

                    // 点击 == 组中 Divine Orb 标签的 ✕ 按钮（真实 Click 路由到 OnRemoveItemChip）。
                    var removeDivineButton = Descendants(window).OfType<Button>()
                        .Single(b => b.Tag is ItemChipViewModel chip && chip.NameEn == "Divine Orb");
                    removeDivineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));

                    var written = FilterWriter.Write(vm.Document);
                    Assert.DoesNotContain("BaseType == \"Divine Orb\"", written);
                    Assert.Contains("BaseType != \"Mirror\"", written);

                    // 再把剩下的 != 组通过界面下拉改为默认包含，绑定写回保留 Mirror 值与 != 组的独立性。
                    var neCombo = Descendants(window).OfType<ComboBox>()
                        .First(c => c.DataContext is ConditionChipGroupViewModel g && g.Keyword == "BaseType" && g.Op == CompareOp.NotEqual);
                    Assert.Equal("!=", neCombo.SelectedValue);
                    neCombo.SelectedValue = "Implicit";
                    neCombo.GetBindingExpression(ComboBox.SelectedValueProperty)?.UpdateSource();
                    WpfTestHost.Pump(TimeSpan.FromMilliseconds(50));

                    var onlyBase = Assert.Single(vm.Document.Rules.Single().FindConditions("BaseType"));
                    Assert.Equal(CompareOp.Implicit, onlyBase.Op);
                    Assert.Equal(new[] { "Mirror" }, onlyBase.Values);
                    Assert.Contains("BaseType \"Mirror\"", FilterWriter.Write(vm.Document));
                }
                finally
                {
                    CloseWindowQuietly(window);
                    foreach (var w in Application.Current?.Windows.OfType<Window>().ToList() ?? new System.Collections.Generic.List<Window>())
                    {
                        CloseWindowQuietly(w);
                    }
                }
            });
        }

        [Fact]
        public void 真实窗口全规则重生成后预览保存与样例保持同步()
        {
            WpfTestHost.Invoke(() =>
            {
                Window? window = null;
                var path = Path.Combine(Path.GetTempPath(), "poe2-ui-regen-" + Guid.NewGuid().ToString("N") + ".filter");
                try
                {
                    var vm = new MainViewModel("Show\n    Rarity Normal Magic Rare\n    BaseType == \"Divine Orb\"\n    Sockets >= 5GGG\n");
                    window = new MainWindow(vm) { Width = 1280, Height = 800 };
                    window.Show();
                    window.UpdateLayout();

                    var rule = vm.Document.Rules.Single();
                    rule.MarkModified();
                    vm.RebuildPreview();
                    // 重新生成文本与原文完全一致时不应误报脏标记。
                    Assert.False(vm.IsDirty);

                    rule.SetConditionValue("ItemLevel", "50");
                    vm.RebuildPreview();
                    window.UpdateLayout();
                    Assert.True(vm.IsDirty);
                    Assert.Contains("Rarity Normal Magic Rare", vm.PreviewText);
                    Assert.Contains("Sockets >= 5GGG", vm.PreviewText);
                    Assert.Contains("ItemLevel 50", vm.PreviewText);

                    Assert.True(vm.SaveToPath(path));
                    Assert.False(vm.IsDirty);
                    var saved = File.ReadAllText(path);
                    Assert.Contains("Rarity Normal Magic Rare", saved);
                    Assert.Contains("Sockets >= 5GGG", saved);
                    window.Close();
                }
                finally
                {
                    CloseWindowQuietly(window);
                    foreach (var w in Application.Current?.Windows.OfType<Window>().ToList() ?? new System.Collections.Generic.List<Window>())
                    {
                        CloseWindowQuietly(w);
                    }

                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
                }
            });
        }
    }
}
