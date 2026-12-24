using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    public enum PickerMode
    {
        Items,
        Uniques,
        Classes
    }

    public sealed class ClassFilterOption
    {
        public ClassFilterOption(string? en, string cn)
        {
            En = en;
            Cn = cn;
        }

        public string? En { get; }

        public string Cn { get; }

        public string Display => En == null ? Cn : $"{Cn}";

        public override string ToString() => Display;
    }

    /// <summary>
    /// 一行可选结果（物品或类别）。
    /// </summary>
    public sealed class ItemPickRow : ObservableObject
    {
        private bool _isSelected;

        public ItemPickRow(ItemEntry item)
        {
            Item = item;
            Display = item.NameCn;
            Sub = string.IsNullOrEmpty(item.ClassCn) ? item.NameEn : $"{item.NameEn} · {item.ClassCn}";
            IsUnknown = item.IsUnknown;
        }

        public ItemPickRow(ClassEntry cls)
        {
            Class = cls;
            Display = cls.Cn;
            Sub = cls.En;
        }

        public ItemPickRow(UniqueEntry unique)
        {
            Unique = unique;
            Display = unique.NameCn;
            Sub = $"{unique.NameEn} · {unique.SubLine}";
        }

        public ItemEntry? Item { get; }

        public ClassEntry? Class { get; }

        public UniqueEntry? Unique { get; }

        public bool IsUnique => Unique != null;

        public string Display { get; }

        public string Sub { get; }

        public bool IsUnknown { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }

    public sealed class ItemPickerViewModel : ObservableObject
    {
        private readonly ItemDatabase _database;
        private readonly List<string> _selectedKeys = new();
        private readonly Dictionary<string, UniqueEntry> _uniquesByKey = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ClassEntry> _classesByKey = new(StringComparer.OrdinalIgnoreCase);
        private string _searchText = string.Empty;
        private ClassFilterOption? _selectedClassFilter;
        private string _newNameEn = string.Empty;
        private string _newNameCn = string.Empty;
        private ClassEntry? _newClass;

        public ItemPickerViewModel(ItemDatabase database, PickerMode mode,
            IEnumerable<string>? initialSelectedKeys = null, bool manageExisting = false)
        {
            _database = database;
            Mode = mode;
            IsManageMode = manageExisting;

            foreach (var unique in database.Uniques)
            {
                _uniquesByKey[unique.NameEn] = unique;
            }

            ClassFilters.Add(new ClassFilterOption(null, "全部"));
            foreach (var cls in database.Classes)
            {
                ClassFilters.Add(new ClassFilterOption(cls.En, cls.Cn));
                _classesByKey[cls.En] = cls;
            }

            _selectedClassFilter = ClassFilters[0];
            NewClasses = new ObservableCollection<ClassEntry>(database.Classes);

            ToggleAllCommand = new RelayCommand(() => SetAll(true));
            ClearSelectionCommand = new RelayCommand(() => SetAll(false));
            ClearAllSelectionCommand = new RelayCommand(ClearAllSelection);
            AddCustomCommand = new RelayCommand(AddCustom, () => _newNameEn.Trim().Length > 0);

            if (initialSelectedKeys != null)
            {
                foreach (var key in initialSelectedKeys.Where(k => !string.IsNullOrWhiteSpace(k)))
                {
                    if (_selectedKeys.All(k => !k.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase)))
                    {
                        _selectedKeys.Add(key.Trim());
                    }
                }
            }

            Refresh();
        }

        public PickerMode Mode { get; }

        public bool IsManageMode { get; }

        public string Title => IsManageMode
            ? Mode switch
            {
                PickerMode.Items => "管理规则物品",
                PickerMode.Uniques => "管理规则传奇物品",
                _ => "管理规则类别"
            }
            : Mode switch
            {
                PickerMode.Items => "添加物品",
                PickerMode.Uniques => "添加传奇物品",
                _ => "添加物品类别"
            };

        public string Hint => Mode switch
        {
            PickerMode.Items => IsManageMode
                ? "已预勾选规则现有的物品（含未收录名称）。单击整行即可勾选/取消，点「确定」后替换这组物品。"
                : "单击整行即可勾选/取消，切换搜索后已选不会丢，确认后写入规则（文件内保存英文内部名）。",
            PickerMode.Uniques => "单击整行勾选。过滤器只能按「基底 + 传奇稀有度」匹配，同基底的其它传奇也会一起命中。",
            _ => IsManageMode ? "单击整行勾选/取消，点「确定」后替换这组类别。" : "按类别中文名搜索，单击行勾选后点「添加」。"
        };

        public string ConfirmButtonText => IsManageMode ? "确定替换" : "添加";

        public bool ShowClassFilter => Mode != PickerMode.Classes;

        /// <summary>补录映射只对普通物品有意义。</summary>
        public bool ShowCustomEntry => Mode == PickerMode.Items;

        public ObservableCollection<ItemPickRow> Rows { get; } = new();

        public ObservableCollection<ClassFilterOption> ClassFilters { get; } = new();

        public ObservableCollection<ClassEntry> NewClasses { get; }

        public ICommand ToggleAllCommand { get; }

        public ICommand ClearSelectionCommand { get; }

        public ICommand ClearAllSelectionCommand { get; }

        public ICommand AddCustomCommand { get; }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    Refresh();
                }
            }
        }

        public ClassFilterOption? SelectedClassFilter
        {
            get => _selectedClassFilter;
            set
            {
                if (SetProperty(ref _selectedClassFilter, value))
                {
                    Refresh();
                }
            }
        }

        /// <summary>已选数量（包含被搜索/筛选暂时隐藏的条目）。</summary>
        public int SelectedCount => _selectedKeys.Count;

        public string SelectionSummary => SelectedCount == 0 ? "尚未选择" : $"已选择 {SelectedCount} 项";

        public string SelectedNamesPreview
        {
            get
            {
                if (_selectedKeys.Count == 0)
                {
                    return "提示：切换搜索或类别时，已勾选的条目会继续保留。";
                }

                var names = _selectedKeys.Take(8).Select(DisplayNameOf);
                return string.Join("、", names) + (_selectedKeys.Count > 8 ? $" 等 {_selectedKeys.Count} 项" : string.Empty);
            }
        }

        public string SelectedNamesToolTip => _selectedKeys.Count == 0
            ? string.Empty
            : string.Join("\n", _selectedKeys.Select(DisplayNameOf));

        private string DisplayNameOf(string key)
        {
            var row = Rows.FirstOrDefault(r => KeyOf(r).Equals(key, StringComparison.OrdinalIgnoreCase));
            if (row != null)
            {
                return row.Display;
            }

            if (Mode == PickerMode.Items)
            {
                return _database.Lookup(key).NameCn;
            }

            if (_classesByKey.TryGetValue(key, out var cls))
            {
                return cls.Cn;
            }

            return _uniquesByKey.TryGetValue(key, out var u) ? u.NameCn : key;
        }

        public string NewNameEn
        {
            get => _newNameEn;
            set
            {
                if (SetProperty(ref _newNameEn, value))
                {
                    (AddCustomCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public string NewNameCn
        {
            get => _newNameCn;
            set => SetProperty(ref _newNameCn, value);
        }

        public ClassEntry? NewClass
        {
            get => _newClass;
            set => SetProperty(ref _newClass, value);
        }

        public string StatusMessage { get; private set; } = string.Empty;

        public void Refresh()
        {
            Rows.Clear();

            if (Mode == PickerMode.Classes)
            {
                foreach (var cls in _database.Classes)
                {
                    if (!string.IsNullOrWhiteSpace(SearchText)
                        && !cls.Cn.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)
                        && !cls.En.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    AddRow(new ItemPickRow(cls));
                }
            }
            else if (Mode == PickerMode.Uniques)
            {
                var classEn = SelectedClassFilter?.En;
                foreach (var unique in _database.SearchUniques(SearchText, classEn))
                {
                    AddRow(new ItemPickRow(unique));
                }
            }
            else
            {
                var classEn = SelectedClassFilter?.En;
                foreach (var entry in _database.Search(SearchText, classEn))
                {
                    AddRow(new ItemPickRow(entry));
                }

                // 未收录的已选物品不会出现在内置库里，补到列表顶部让玩家看得见、也能取消勾选
                var extraUnknown = _selectedKeys
                    .Where(k => Rows.All(r => !KeyOf(r).Equals(k, StringComparison.OrdinalIgnoreCase)))
                    .Where(k => string.IsNullOrWhiteSpace(SearchText)
                                || k.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Where(k => SelectedClassFilter?.En == null || string.IsNullOrEmpty(_database.Lookup(k).ClassEn))
                    .ToList();
                for (var i = extraUnknown.Count - 1; i >= 0; i--)
                {
                    AddRow(new ItemPickRow(_database.Lookup(extraUnknown[i])), insertAt: 0);
                }
            }

            RaiseSelectionChanged();
        }

        private static string KeyOf(ItemPickRow row) =>
            row.Item?.NameEn ?? row.Unique?.NameEn ?? row.Class?.En ?? row.Display;

        private void AddRow(ItemPickRow row, int insertAt = -1)
        {
            // 用独立的选中集合记录状态，切换搜索/类别时勾选不会丢
            row.IsSelected = _selectedKeys.Contains(KeyOf(row), StringComparer.OrdinalIgnoreCase);

            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(ItemPickRow.IsSelected))
                {
                    return;
                }

                SetSelected(KeyOf(row), row.IsSelected);
                RaiseSelectionChanged();
            };

            if (insertAt >= 0)
            {
                Rows.Insert(insertAt, row);
            }
            else
            {
                Rows.Add(row);
            }
        }

        private void SetSelected(string key, bool selected)
        {
            if (selected)
            {
                if (!_selectedKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
                {
                    _selectedKeys.Add(key);
                }
            }
            else
            {
                _selectedKeys.RemoveAll(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
            }
        }

        private void SetAll(bool selected)
        {
            // 「全选当前 / 取消当前」只作用于当前筛选可见的 Rows，不动其它搜索里选中的项
            foreach (var row in Rows)
            {
                row.IsSelected = selected;
            }

            RaiseSelectionChanged();
        }

        /// <summary>清空全部已选（包括当前被搜索/类别筛选隐藏起来的已选项）。</summary>
        public void ClearAllSelection()
        {
            foreach (var row in Rows)
            {
                row.IsSelected = false;
            }

            _selectedKeys.Clear();
            RaiseSelectionChanged();
        }

        /// <summary>搜索框按回车：勾选/取消当前第一条结果，而不是直接提交整窗。</summary>
        public bool ToggleFirstVisibleRow()
        {
            if (Rows.Count == 0)
            {
                return false;
            }

            Rows[0].IsSelected = !Rows[0].IsSelected;
            return true;
        }

        private void RaiseSelectionChanged()
        {
            RaisePropertyChanged(nameof(SelectedCount), nameof(SelectionSummary),
                nameof(SelectedNamesPreview), nameof(SelectedNamesToolTip));
        }

        public IReadOnlyList<ItemEntry> PickedItems =>
            Mode != PickerMode.Items
                ? Array.Empty<ItemEntry>()
                : _selectedKeys.Select(_database.Lookup).ToList();

        public IReadOnlyList<UniqueEntry> PickedUniques =>
            Mode != PickerMode.Uniques
                ? Array.Empty<UniqueEntry>()
                : _selectedKeys.Where(_uniquesByKey.ContainsKey).Select(k => _uniquesByKey[k]).ToList();

        public IReadOnlyList<string> PickedClasses =>
            Mode != PickerMode.Classes
                ? Array.Empty<string>()
                : _selectedKeys.Where(_classesByKey.ContainsKey).ToList();

        /// <summary>未收录名称可以直接补录到用户映射表。</summary>
        public void AddCustom()
        {
            var nameEn = NewNameEn.Trim();
            if (nameEn.Length == 0)
            {
                return;
            }

            var classEn = NewClass?.En ?? SelectedClassFilter?.En ?? string.Empty;
            _database.AddOrUpdateUserItem(nameEn, string.IsNullOrWhiteSpace(NewNameCn) ? nameEn : NewNameCn.Trim(), classEn);
            StatusMessage = $"已补录并勾选：{nameEn}";

            NewNameEn = string.Empty;
            NewNameCn = string.Empty;
            Refresh();

            var row = Rows.FirstOrDefault(r => r.Item != null && r.Item.NameEn.Equals(nameEn, StringComparison.OrdinalIgnoreCase));
            if (row != null)
            {
                row.IsSelected = true;
            }
            else
            {
                SetSelected(nameEn, true);
            }

            RaiseSelectionChanged();
            RaisePropertyChanged(nameof(StatusMessage));
        }
    }
}
