using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Views
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;
        private MediaPlayer? _mediaPlayer;
        private double _lastPreviewWidth = 440;
        private bool _committingEdits;
        private bool _syncingListSelection;
        private FilterRule? _lastScrolledPreviewModel;

        public MainWindow() : this(null)
        {
        }

        /// <summary>允许注入 MainViewModel 便于自动化交互测试与预览；默认走应用正常启动流程。</summary>
        public MainWindow(MainViewModel? viewModel)
        {
            InitializeComponent();
            Infrastructure.WindowChromeHelper.ApplyDarkTitleBar(this);

            _vm = viewModel ?? new MainViewModel();
            DataContext = _vm;
            _vm.CommitPendingEdits = CommitPendingControlEdits;
            _vm.GetMultiSelectedRules = () => RuleList.SelectedItems.OfType<RuleViewModel>().Select(v => v.Model).ToList();
            _vm.ShowMergeDialog = OpenMergeDialog;
            _vm.ExternalSaveDecisionProvider = message => ExternalConflictWindow.Prompt(this, message);
            _vm.PropertyChanged += OnViewModelPropertyChanged;

            Loaded += OnLoaded;
            Closing += OnClosing;
            Closed += (_, _) =>
            {
                _mediaPlayer?.Stop();
                _mediaPlayer?.Close();
                _mediaPlayer = null;
                _vm.PropertyChanged -= OnViewModelPropertyChanged;
                _vm.CommitPendingEdits = null;
                _vm.GetMultiSelectedRules = null;
                _vm.ShowMergeDialog = null;
                _vm.ExternalSaveDecisionProvider = null;
                _vm.StopTimers(flushSettings: false);
            };
        }

        private void OpenMergeDialog()
        {
            CommitPendingControlEdits();
            var window = new MergeUpstreamWindow(_vm, null, isDialog: true) { Owner = this };
            window.ShowDialog();
        }

        /// <summary>拖拽 .filter 文件到窗口打开：先走未保存确认（保存/放弃/取消），确认后按真实文件打开并记忆路径。</summary>
        public bool OpenDroppedFilterFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)
                || !path.EndsWith(".filter", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            CommitPendingControlEdits();
            _vm.PrepareForDocumentAction();
            if (!_vm.ConfirmDiscardChanges())
            {
                _vm.StatusMessage = "已取消拖拽打开（保留当前未保存内容）";
                return false;
            }

            _vm.OpenFileFromPath(path, remember: true);
            return true;
        }

        private void OnWindowDragOver(object sender, DragEventArgs e)
        {
            e.Effects = TryGetFirstFilterFile(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (TryGetFirstFilterFile(e.Data, out var filePath))
            {
                OpenDroppedFilterFile(filePath!);
            }

            e.Handled = true;
        }

        private static bool TryGetFirstFilterFile(IDataObject data, out string? filePath)
        {
            filePath = null;
            if (!data.GetDataPresent(DataFormats.FileDrop) || data.GetData(DataFormats.FileDrop) is not string[] files)
            {
                return false;
            }

            filePath = files.FirstOrDefault(f => f.EndsWith(".filter", StringComparison.OrdinalIgnoreCase));
            return filePath != null;
        }

        /// <summary>强制提交主窗口中所有 TextBox 的待更新绑定（包括 Delay 与 LostFocus 模式），供 Ctrl+S/撤销/关窗前调用。</summary>
        internal void CommitPendingControlEdits()
        {
            if (_committingEdits)
            {
                return;
            }

            _committingEdits = true;
            try
            {
                var boxes = new HashSet<TextBox>();
                CollectTextBoxes(this, boxes);
                if (Keyboard.FocusedElement is TextBox focused)
                {
                    boxes.Add(focused);
                }

                foreach (var box in boxes)
                {
                    BindingExpression? expression = box.GetBindingExpression(TextBox.TextProperty);
                    expression?.UpdateSource();
                }
            }
            finally
            {
                _committingEdits = false;
            }
        }

        private static void CollectTextBoxes(DependencyObject node, HashSet<TextBox> result)
        {
            if (node is not Visual)
            {
                return;
            }

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is TextBox tb)
                {
                    result.Add(tb);
                }

                CollectTextBoxes(child, result);
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var workArea = SystemParameters.WorkArea;
            if (_vm.Settings.WindowWidth >= MinWidth && _vm.Settings.WindowHeight >= MinHeight)
            {
                Width = Math.Min(_vm.Settings.WindowWidth, workArea.Width);
                Height = Math.Min(_vm.Settings.WindowHeight, workArea.Height);
            }

            if (_vm.Settings.WindowLeft is { } left && _vm.Settings.WindowTop is { } top)
            {
                var rect = new Rect(left, top, Width, Height);
                if (rect.IntersectsWith(workArea))
                {
                    Left = left;
                    Top = top;
                }
            }

            if (_vm.Settings.WindowMaximized)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => WindowState = WindowState.Maximized));
            }

            RulesColumn.Width = new GridLength(Math.Clamp(_vm.Settings.RulesPaneWidth, 240, 560));
            _lastPreviewWidth = Math.Clamp(_vm.Settings.PreviewPaneWidth, 280, 760);
            ApplyPreviewVisibility();
            UpdatePlaceholder();
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            _vm.PrepareForDocumentAction();
            if (!_vm.ConfirmDiscardChanges())
            {
                e.Cancel = true;
                return;
            }

            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _vm.Settings.WindowWidth = bounds.Width;
            _vm.Settings.WindowHeight = bounds.Height;
            _vm.Settings.WindowLeft = bounds.Left;
            _vm.Settings.WindowTop = bounds.Top;
            _vm.Settings.WindowMaximized = WindowState == WindowState.Maximized;
            _vm.Settings.RulesPaneWidth = RulesColumn.ActualWidth > 0 ? RulesColumn.ActualWidth : RulesColumn.Width.Value;
            if (!_vm.Settings.PreviewCollapsed)
            {
                _vm.Settings.PreviewPaneWidth = PreviewColumn.ActualWidth > 0 ? PreviewColumn.ActualWidth : PreviewColumn.Width.Value;
            }

            _vm.FlushSettings();
            _vm.SaveWindowSettingsNow();
        }

        private void ApplyPreviewVisibility()
        {
            var collapsed = _vm.Settings.PreviewCollapsed;
            PreviewColumn.MinWidth = collapsed ? 0 : 280;
            PreviewColumn.Width = collapsed ? new GridLength(0) : new GridLength(_lastPreviewWidth);
            PreviewPane.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            PreviewSplitter.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            PreviewSplitterColumn.Width = collapsed ? new GridLength(0) : new GridLength(1);
            PreviewToggleButton.Content = collapsed ? "展开文本预览" : "收起文本预览";
        }

        private void OnTogglePreviewPane(object sender, RoutedEventArgs e)
        {
            CommitPendingControlEdits();
            if (!_vm.Settings.PreviewCollapsed)
            {
                _lastPreviewWidth = PreviewColumn.ActualWidth > 0 ? PreviewColumn.ActualWidth : _lastPreviewWidth;
            }

            _vm.Settings.PreviewCollapsed = !_vm.Settings.PreviewCollapsed;
            _vm.SaveWindowSettingsNow();
            ApplyPreviewVisibility();
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedBlock) && _vm.SelectedBlock != null)
            {
                var model = _vm.SelectedBlock.Rule?.Model;
                if (model != null && !ReferenceEquals(model, _lastScrolledPreviewModel))
                {
                    _lastScrolledPreviewModel = model;
                    PreviewList.ScrollIntoView(_vm.SelectedBlock);
                }
            }
            else if (e.PropertyName == nameof(MainViewModel.SelectedEntry) && _vm.SelectedEntry != null)
            {
                var entry = _vm.SelectedEntry;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    RuleList.ScrollIntoView(entry);
                }));
            }
            else if (e.PropertyName == nameof(MainViewModel.SearchText))
            {
                UpdatePlaceholder();
            }
        }

        private void UpdatePlaceholder()
        {
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(_vm.SearchText) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnClearSearch(object sender, RoutedEventArgs e)
        {
            SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            _vm.SearchText = string.Empty;
            SearchBox.Focus();
        }

        private void OnSaveSampleAs(object sender, RoutedEventArgs e) => _vm.SaveAs();

        // ==================== 快捷键 ====================

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Handled)
            {
                return;
            }

            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            var inTextBox = Keyboard.FocusedElement is TextBox;

            if (ctrl && e.Key == Key.S)
            {
                CommitPendingControlEdits();
                if (shift)
                {
                    _vm.SaveAs();
                }
                else
                {
                    _vm.Save();
                }

                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.O)
            {
                CommitPendingControlEdits();
                _vm.OpenCommand.Execute(null);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.N)
            {
                CommitPendingControlEdits();
                _vm.NewCommand.Execute(null);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.F)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && ReferenceEquals(Keyboard.FocusedElement, SearchBox))
            {
                SearchBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                if (!string.IsNullOrEmpty(_vm.SearchText))
                {
                    _vm.SearchText = string.Empty;
                }

                RuleList.Focus();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.Z)
            {
                // 输入框也统一走文档级撤销，避免 TextBox 原生栈与 VM 快照栈互相污染。
                CommitPendingControlEdits();
                RunUndoRedoPreservingCaret(isUndo: true);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.Y)
            {
                CommitPendingControlEdits();
                RunUndoRedoPreservingCaret(isUndo: false);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.D && !inTextBox)
            {
                _vm.DuplicateRuleCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && !inTextBox && Keyboard.FocusedElement is not ButtonBase
                     && !(EditTabs.IsKeyboardFocusWithin))
            {
                _vm.DeleteRuleCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.F5)
            {
                CommitPendingControlEdits();
                _vm.ReloadCommand.Execute(null);
                e.Handled = true;
            }
        }

        private void RunUndoRedoPreservingCaret(bool isUndo)
        {
            var focusedBox = Keyboard.FocusedElement as TextBox;
            var caretIndex = focusedBox?.CaretIndex ?? -1;

            if (isUndo)
            {
                _vm.UndoCommand.Execute(null);
            }
            else
            {
                _vm.RedoCommand.Execute(null);
            }

            if (focusedBox == null)
            {
                return;
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                focusedBox.Focus();
                focusedBox.CaretIndex = Math.Clamp(caretIndex, 0, focusedBox.Text?.Length ?? 0);
            }));
        }

        // ==================== 左栏列表交互 ====================

        private void OnRuleListPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source)
            {
                return;
            }

            var item = FindAncestor<ListBoxItem>(source, RuleList);
            if (item?.DataContext is SectionEntry section)
            {
                _vm.ToggleSectionExpanded(section);
                e.Handled = true;
            }
        }

        private void OnRuleListPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source)
            {
                return;
            }

            var item = FindAncestor<ListBoxItem>(source, RuleList);
            if (item?.DataContext is RuleViewModel ruleVm)
            {
                // 右键点在已多选集合中的规则上时保留多选；点在未选中的规则上则只选这一条。
                if (!RuleList.SelectedItems.Contains(ruleVm))
                {
                    RuleList.SelectedItems.Clear();
                    RuleList.SelectedItems.Add(ruleVm);
                }
            }
        }

        private void OnRuleListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingListSelection)
            {
                return;
            }

            // Extended 模式下框选或全选可能把分组标题一并选中，统一剔除分组行只保留规则。
            var sections = RuleList.SelectedItems.OfType<SectionEntry>().Cast<object>().ToList();
            if (sections.Count > 0)
            {
                _syncingListSelection = true;
                try
                {
                    foreach (var section in sections)
                    {
                        RuleList.SelectedItems.Remove(section);
                    }
                }
                finally
                {
                    _syncingListSelection = false;
                }
            }

            // 注意：不要在此处回写 RuleList.SelectedItem，否则 WPF 会清空 SelectedItems 把多选折叠成单选。
            // VM 的 SelectedEntry setter 本身会忽略 SectionEntry，保持右侧编辑目标为最近的有效规则即可。
            _vm.NotifySelectionSetChanged();
        }

        // ==================== 物品 / 类别 ====================

        private void OnAddItemToGroup(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: ConditionChipGroupViewModel group })
            {
                return;
            }

            var items = ItemPickerWindow.PickItems(this, _vm.Database);
            if (items != null && items.Count > 0)
            {
                _vm.AddItemsToGroup(group, items);
            }
        }

        private void OnEditItemsForGroup(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ConditionChipGroupViewModel group })
            {
                EditItemsInGroup(group);
            }
        }

        private void EditItemsInGroup(ConditionChipGroupViewModel group)
        {
            var picked = ItemPickerWindow.ManageItems(this, _vm.Database, group.Values.ToList());
            if (picked != null)
            {
                _vm.ReplaceItemsInGroup(group, picked);
            }
        }

        private void OnItemChipClick(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject) || e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            if ((sender as FrameworkElement)?.DataContext is ItemChipViewModel { Group: { } group })
            {
                EditItemsInGroup(group);
            }
        }

        private void OnClassChipClick(object sender, MouseButtonEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject) || e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            if ((sender as FrameworkElement)?.DataContext is ItemChipViewModel { Group: { } group })
            {
                EditClassesInGroup(group);
            }
        }

        private void OnAddClassToGroup(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: ConditionChipGroupViewModel group })
            {
                return;
            }

            var picked = ItemPickerWindow.PickClasses(this, _vm.Database);
            if (picked != null && picked.Count > 0)
            {
                _vm.AddClassesToGroup(group, picked);
            }
        }

        private void OnEditClassesForGroup(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ConditionChipGroupViewModel group })
            {
                EditClassesInGroup(group);
            }
        }

        private void EditClassesInGroup(ConditionChipGroupViewModel group)
        {
            var picked = ItemPickerWindow.ManageClasses(this, _vm.Database, group.Values.ToList());
            if (picked != null)
            {
                _vm.ReplaceClassesInGroup(group, picked);
            }
        }

        private void OnRemoveChipGroup(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ConditionChipGroupViewModel group })
            {
                _vm.RemoveChipGroup(group);
            }
        }

        private void OnRemoveRarityGroup(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: RarityGroupViewModel group })
            {
                _vm.RemoveRarityGroup(group);
            }
        }

        private void OnAddUnique(object sender, RoutedEventArgs e)
        {
            if (!EnsureRuleSelected())
            {
                return;
            }

            var uniques = ItemPickerWindow.PickUniques(this, _vm.Database);
            if (uniques != null && uniques.Count > 0)
            {
                _vm.AddUniquesToSelected(uniques);
            }
        }

        private bool EnsureRuleSelected()
        {
            if (_vm.SelectedRule != null)
            {
                return true;
            }

            Poe2FilterEditor.Services.UserPromptService.Show("请先在左侧选择一条规则（或点击「＋ 新增规则」创建草稿）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        private void OnRemoveItemChip(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: ItemChipViewModel chip })
            {
                return;
            }

            if (chip.Group != null)
            {
                _vm.RemoveItemFromGroup(chip.Group, chip.NameEn);
            }
            else
            {
                _vm.RemoveItemFromSelected(chip.NameEn);
            }
        }

        private void OnRemoveClassChip(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: ItemChipViewModel chip })
            {
                return;
            }

            if (chip.Group != null)
            {
                _vm.RemoveClassFromGroup(chip.Group, chip.NameEn);
            }
            else
            {
                _vm.RemoveClassFromSelected(chip.NameEn);
            }
        }

        private void OnApplyIssueFix(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: ValidationIssue issue })
            {
                _vm.ApplyQuickFixToIssue(issue);
                e.Handled = true;
            }
        }

        private void OnBeginEditOtherCondition(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: OtherConditionItemViewModel item })
            {
                item.BeginEdit();
            }
        }

        private void OnCancelOtherConditionEdit(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: OtherConditionItemViewModel item })
            {
                item.CancelEdit();
            }
        }

        private void OnConfirmOtherConditionEdit(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: OtherConditionItemViewModel item })
            {
                return;
            }

            CommitPendingControlEdits();
            var ok = item.Owner.TryUpdateOtherConditionInstance(item, item.EditText, out var message);
            if (ok)
            {
                _vm.StatusMessage = message;
                _vm.CustomConditionStatus = message;
            }
            else
            {
                item.EditStatus = message;
            }
        }

        private void OnRemoveOtherCondition(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: OtherConditionItemViewModel item })
            {
                item.Owner.RemoveOtherConditionInstance(item);
                _vm.StatusMessage = "已移除这一条条件实例（Ctrl+Z 可撤销）";
            }
        }

        private void OnBeginEditOtherAction(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: OtherActionItemViewModel item })
            {
                item.BeginEdit();
            }
        }

        private void OnCancelOtherActionEdit(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: OtherActionItemViewModel item })
            {
                item.CancelEdit();
            }
        }

        private void OnConfirmOtherActionEdit(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: OtherActionItemViewModel item })
            {
                return;
            }

            CommitPendingControlEdits();
            var ok = item.Owner.TryUpdateOtherActionInstance(item, item.EditText, out var message);
            if (ok)
            {
                _vm.StatusMessage = message;
            }
            else
            {
                item.EditStatus = message;
            }
        }

        private void OnRemoveOtherAction(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: OtherActionItemViewModel item })
            {
                item.Owner.RemoveOtherActionInstance(item);
                _vm.StatusMessage = "已移除这一条动作实例（Ctrl+Z 可撤销）";
            }
        }

        private void OnRemoveExtraLine(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: int index })
            {
                _vm.RemoveExtraLineFromSelected(index);
            }
        }

        private static bool IsInsideButton(DependencyObject? node)
        {
            var current = node;
            while (current != null)
            {
                if (current is ButtonBase)
                {
                    return true;
                }

                current = current is Visual ? VisualTreeHelper.GetParent(current) : null;
            }

            return false;
        }

        private static T? FindAncestor<T>(DependencyObject node, DependencyObject boundary) where T : DependencyObject
        {
            var current = node;
            while (current != null)
            {
                if (current is T match)
                {
                    return match;
                }

                if (ReferenceEquals(current, boundary))
                {
                    break;
                }

                current = current is Visual ? VisualTreeHelper.GetParent(current) : null;
            }

            return null;
        }

        // ==================== 颜色 ====================

        private void OnPickBorderColor(object sender, RoutedEventArgs e) => PickColorFor("SetBorderColor", r => r.BorderColor, (r, c) => r.BorderColor = c);

        private void OnPickBackgroundColor(object sender, RoutedEventArgs e) => PickColorFor("SetBackgroundColor", r => r.BackgroundColor, (r, c) => r.BackgroundColor = c);

        private void OnPickTextColor(object sender, RoutedEventArgs e) => PickColorFor("SetTextColor", r => r.TextColor, (r, c) => r.TextColor = c);

        private void PickColorFor(string keyword, Func<RuleViewModel, FilterColor> getter, Action<RuleViewModel, FilterColor> setter)
        {
            CommitPendingControlEdits();
            var rule = _vm.SelectedRule;
            if (rule == null)
            {
                return;
            }

            var picker = new ColorPickerWindow(FilterCatalog.ChineseOfAction(keyword), getter(rule))
            {
                Owner = this
            };

            if (picker.ShowDialog() == true)
            {
                setter(rule, picker.SelectedColor);
            }
        }

        private void OnClearBorderColor(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveAction("SetBorderColor");

        private void OnClearBackgroundColor(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveAction("SetBackgroundColor");

        private void OnClearTextColor(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveAction("SetTextColor");

        private void OnClearEffect(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveAction("PlayEffect");

        private void OnClearMinimap(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveAction("MinimapIcon");

        private void OnAppearanceExpanderExpanded(object? sender, RoutedEventArgs e) => _vm.RefreshAppearanceTargets();

        // ==================== 音效 ====================

        private void OnBrowseSound(object sender, RoutedEventArgs e)
        {
            var rule = _vm.SelectedRule;
            if (rule == null)
            {
                return;
            }

            var filterDirectory = _vm.Document.FilePath == null ? null : Path.GetDirectoryName(_vm.Document.FilePath);
            var picked = SoundService.PickFile(filterDirectory);
            if (picked == null)
            {
                return;
            }

            rule.SoundPath = ToFilterRelativePath(picked, filterDirectory);
        }

        private static string ToFilterRelativePath(string file, string? filterDirectory)
        {
            if (string.IsNullOrEmpty(filterDirectory))
            {
                return Path.GetFileName(file);
            }

            try
            {
                var relative = Path.GetRelativePath(filterDirectory, file);
                if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
                {
                    return relative.Replace('\\', '/');
                }
            }
            catch
            {
                // 忽略，回退为绝对路径
            }

            return file.Replace('\\', '/');
        }

        private void OnGenerateSoundPath(object sender, RoutedEventArgs e)
        {
            var rule = _vm.SelectedRule;
            if (rule == null)
            {
                return;
            }

            var suggestion = rule.SuggestSoundPath();
            if (!string.IsNullOrEmpty(suggestion))
            {
                rule.SoundPath = suggestion;
            }
        }

        private void OnPlaySound(object sender, RoutedEventArgs e)
        {
            CommitPendingControlEdits();
            var rule = _vm.SelectedRule;
            if (rule == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(rule.SoundPath) || FilterCatalog.IsNone(rule.SoundPath))
            {
                Poe2FilterEditor.Services.UserPromptService.Show(
                    FilterCatalog.IsNone(rule.SoundPath)
                        ? "这条规则的自定义音效被设为关闭（None）。如需试听请先填写音频文件路径。"
                        : rule.HasBuiltinSound
                            ? $"这条规则当前使用的是游戏内置提示音（PlayAlertSound，ID {rule.BuiltinSoundId}），本地没有对应的音频文件可直接播放，请放进游戏后试听。\n\n如需在这里试听，请先在上方设置一个自定义音效文件路径。"
                            : "当前规则尚未设置提示音文件。请先选择自定义音效文件（内置提示音 ID 需在游戏内试听）。",
                    "试听说明",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            // 分号分隔多音效时，试听第一个本地存在的文件。
            var soundPaths = SoundService.SplitPaths(rule.SoundPath);
            string? resolved = null;
            foreach (var path in soundPaths)
            {
                var candidate = SoundService.Resolve(path, _vm.Document.FilePath, _vm.Settings.SoundRootDirectory);
                if (candidate != null && File.Exists(candidate))
                {
                    resolved = candidate;
                    break;
                }
            }

            if (resolved == null)
            {
                Poe2FilterEditor.Services.UserPromptService.Show("本地没有找到这些音效文件，无法试听。请检查路径或先在「设置」中指定音效根目录。", "试听", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                _mediaPlayer?.Stop();
                _mediaPlayer?.Close();
                _mediaPlayer = new MediaPlayer { Volume = ComputePlayerVolume(rule.VolumeText) };
                _mediaPlayer.Open(new Uri(Path.GetFullPath(resolved)));
                _mediaPlayer.Play();

                _ = int.TryParse(rule.VolumeText, out var volumePercent);
                var multiNote = soundPaths.Length > 1 ? $"（多音效列表共 {soundPaths.Length} 个文件，试听 {Path.GetFileName(resolved)}）" : string.Empty;
                _vm.StatusMessage = volumePercent > 100
                    ? $"正在试听（系统播放器上限 100%；规则设置的 {volumePercent}% 增强音量请在游戏内试听）{multiNote}"
                    : $"正在试听自定义音效（音量 {volumePercent}%）{multiNote}";
            }
            catch (Exception ex)
            {
                Poe2FilterEditor.Services.UserPromptService.Show($"播放失败：{ex.Message}", "试听", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static double ComputePlayerVolume(string? volumeText)
        {
            if (!int.TryParse(volumeText, out var v) || v <= 0)
            {
                return v == 0 ? 0.0 : 1.0;
            }

            return Math.Clamp(v / 100.0, 0.0, 1.0);
        }

        private void OnClearCustomSound(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveCustomSound();

        private void OnRemoveAllSounds(object sender, RoutedEventArgs e) => _vm.SelectedRule?.RemoveAllSounds();

        // ==================== 其他 ====================

        private void OnOpenSettings(object sender, RoutedEventArgs e)
        {
            CommitPendingControlEdits();
            var window = new SettingsWindow(_vm) { Owner = this };
            window.ShowDialog();
            _vm.FlushSettings();
        }

        private void OnShowIssues(object sender, RoutedEventArgs e)
        {
            _vm.ShowIssues = !_vm.ShowIssues;
        }

        private void OnCloseIssues(object sender, RoutedEventArgs e)
        {
            _vm.ShowIssues = false;
        }

        private void OnIssueSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IssuesList.SelectedItem is ValidationIssue issue)
            {
                _vm.SelectIssue(issue);
            }
        }
    }
}
