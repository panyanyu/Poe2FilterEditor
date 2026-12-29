using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Views
{
    public partial class ItemPickerWindow : Window
    {
        private readonly ItemPickerViewModel _vm;

        public ItemPickerWindow(ItemDatabase database, PickerMode mode,
            IEnumerable<string>? initialSelectedKeys = null, bool manageExisting = false)
        {
            InitializeComponent();
            Infrastructure.WindowChromeHelper.ApplyDarkTitleBar(this);

            _vm = new ItemPickerViewModel(database, mode, initialSelectedKeys, manageExisting);
            DataContext = _vm;
        }

        /// <summary>打开物品选择器，返回勾选的物品；取消时返回 null。</summary>
        public static IReadOnlyList<ItemEntry>? PickItems(Window owner, ItemDatabase database)
        {
            var window = new ItemPickerWindow(database, PickerMode.Items) { Owner = owner };
            return window.ShowDialog() == true ? window._vm.PickedItems : null;
        }

        /// <summary>管理一组已有物品：预勾选现有物品并允许确认空列表（清空该组物品）。</summary>
        public static IReadOnlyList<ItemEntry>? ManageItems(Window owner, ItemDatabase database, IEnumerable<string> existingKeys)
        {
            var window = new ItemPickerWindow(database, PickerMode.Items, existingKeys, true) { Owner = owner };
            return window.ShowDialog() == true ? window._vm.PickedItems : null;
        }

        public static IReadOnlyList<UniqueEntry>? PickUniques(Window owner, ItemDatabase database)
        {
            var window = new ItemPickerWindow(database, PickerMode.Uniques) { Owner = owner };
            return window.ShowDialog() == true ? window._vm.PickedUniques : null;
        }

        public static IReadOnlyList<string>? PickClasses(Window owner, ItemDatabase database)
        {
            var window = new ItemPickerWindow(database, PickerMode.Classes) { Owner = owner };
            return window.ShowDialog() == true ? window._vm.PickedClasses : null;
        }

        public static IReadOnlyList<string>? ManageClasses(Window owner, ItemDatabase database, IEnumerable<string> existingKeys)
        {
            var window = new ItemPickerWindow(database, PickerMode.Classes, existingKeys, true) { Owner = owner };
            return window.ShowDialog() == true ? window._vm.PickedClasses : null;
        }

        private void OnConfirm(object sender, RoutedEventArgs e)
        {
            var count = _vm.Mode switch
            {
                PickerMode.Items => _vm.PickedItems.Count,
                PickerMode.Uniques => _vm.PickedUniques.Count,
                _ => _vm.PickedClasses.Count
            };

            if (count == 0 && !_vm.IsManageMode)
            {
                Poe2FilterEditor.Services.UserPromptService.Show("请至少勾选一项（单击列表整行任意位置即可勾选）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            DialogResult = true;
        }

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

        private void OnSelectAllClick(object sender, RoutedEventArgs e)
        {
            if (_vm.Rows.Count > 50)
            {
                var confirm = Poe2FilterEditor.Services.UserPromptService.Show(
                    $"当前未加窄筛选，共 {_vm.Rows.Count} 项，全选后会在规则里生成很长的物品列表。\n\n确定要全部选中吗？（建议先在上方输入关键字或选择类别缩小范围）",
                    "大批量选择确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            _vm.ToggleAllCommand.Execute(null);
        }

        private void OnRowsPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not DependencyObject source)
            {
                return;
            }

            // 点在复选框本身的区域交给 CheckBox 原生处理，避免双重翻转
            var element = source;
            while (element != null && !ReferenceEquals(element, RowsList))
            {
                if (element is CheckBox || element is ButtonBase)
                {
                    return;
                }

                element = element is Visual ? VisualTreeHelper.GetParent(element) : null;
            }

            var container = FindAncestor<ListBoxItem>(source);
            if (container?.DataContext is not ItemPickRow row)
            {
                return;
            }

            RowsList.SelectedItem = row;
            row.IsSelected = !row.IsSelected;
            e.Handled = true;
        }

        private void OnPickerKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                e.Handled = true;
                return;
            }

            if (e.Key != Key.Enter)
            {
                return;
            }

            if (ReferenceEquals(e.OriginalSource, PickerSearchBox))
            {
                _vm.ToggleFirstVisibleRow();
                e.Handled = true;
            }
            else if (ReferenceEquals(e.OriginalSource, NewNameEnBox) || ReferenceEquals(e.OriginalSource, NewNameCnBox))
            {
                if (_vm.AddCustomCommand.CanExecute(null))
                {
                    _vm.AddCustomCommand.Execute(null);
                }

                e.Handled = true;
            }
        }

        private static T? FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            var current = node;
            while (current != null)
            {
                if (current is T match)
                {
                    return match;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return null;
        }

    }
}
