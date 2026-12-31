using System;
using System.Collections.Generic;
using System.Linq;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>数值条件（物品等级、掉落等级…）。</summary>
    public sealed class NumericConditionViewModel : ObservableObject
    {
        private readonly RuleViewModel _owner;
        private bool _isEnabled;
        private string _operator = ">=";
        private string _valueText = string.Empty;
        private bool _hasError;

        public NumericConditionViewModel(RuleViewModel owner, string keyword, string chineseName, string description = "")
        {
            _owner = owner;
            Keyword = keyword;
            ChineseName = chineseName;
            Description = description;
        }

        public string Keyword { get; }

        public string ChineseName { get; }

        public string Description { get; }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (SetProperty(ref _isEnabled, value))
                {
                    _owner.ApplyNumeric(this);
                }
            }
        }

        public string Operator
        {
            get => _operator;
            set
            {
                if (SetProperty(ref _operator, value))
                {
                    _owner.ApplyNumeric(this);
                }
            }
        }

        public string ValueText
        {
            get => _valueText;
            set
            {
                if (SetProperty(ref _valueText, value))
                {
                    // 连续打字合并为一次撤销记录
                    _owner.ApplyNumeric(this, isTyping: true);
                }
            }
        }

        /// <summary>输入不是有效整数时由界面标红提示。</summary>
        public bool HasError
        {
            get => _hasError;
            set => SetProperty(ref _hasError, value);
        }

        public IReadOnlyList<NamedChoice> OperatorChoices => NamedChoice.Operators;
    }

    /// <summary>布尔条件（已腐化、已鉴定…），三态：不限 / 是 / 否。</summary>
    public sealed class BooleanConditionViewModel : ObservableObject
    {
        private readonly RuleViewModel _owner;
        private string _value = string.Empty;

        public BooleanConditionViewModel(RuleViewModel owner, string keyword, string chineseName, string description = "")
        {
            _owner = owner;
            Keyword = keyword;
            ChineseName = chineseName;
            Description = description;
        }

        public string Keyword { get; }

        public string ChineseName { get; }

        public string Description { get; }

        public string Value
        {
            get => _value;
            set
            {
                if (SetProperty(ref _value, value ?? string.Empty))
                {
                    _owner.ApplyBoolean(this);
                }
            }
        }

        public IReadOnlyList<NamedChoice> Choices => NamedChoice.Booleans;
    }

    /// <summary>BaseType / Class 按比较符划分的一组标签：增删本组标签只改本组条件行，绝不跨比较符压平。</summary>
    public sealed class ConditionChipGroupViewModel : ObservableObject
    {
        private readonly RuleViewModel _owner;
        private readonly IReadOnlyList<NamedChoice> _operatorChoices;
        private string _operator;

        public ConditionChipGroupViewModel(
            RuleViewModel owner,
            string keyword,
            CompareOp op,
            IReadOnlyList<FilterCondition> lines,
            IReadOnlyList<string> values,
            Func<string, ItemEntry> entryFactory,
            bool showChinese)
        {
            _owner = owner;
            Keyword = keyword;
            Lines = lines;
            Values = values;
            _operator = FilterCondition.ToOperatorValue(op);

            var choices = new List<NamedChoice>(NamedChoice.ChipOperators);
            var currentOpValue = FilterCondition.ToOperatorValue(op);
            if (choices.All(c => c.Value != currentOpValue))
            {
                choices.Add(new NamedChoice(currentOpValue, FilterCondition.OpSymbols[op].Length > 0 ? FilterCondition.OpSymbols[op] : "默认"));
            }

            _operatorChoices = choices;
            Chips = values.Select(v => new ItemChipViewModel(entryFactory(v), showChinese, this)).ToList();
        }

        public RuleViewModel Rule => _owner;

        public string Keyword { get; }

        public IReadOnlyList<FilterCondition> Lines { get; }

        public IReadOnlyList<string> Values { get; }

        public IReadOnlyList<ItemChipViewModel> Chips { get; }

        public CompareOp Op => FilterCondition.FromOperatorValue(Operator);

        public string Operator
        {
            get => _operator;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? "Implicit" : value;
                if (normalized == _operator)
                {
                    return;
                }

                // 虚拟空分组（模型里还没有该条件）只改本地默认算符，不在过滤器里生成空条件行。
                if (Lines.Count == 0)
                {
                    if (SetProperty(ref _operator, normalized))
                    {
                        NotifyDerivedChanged();
                        _owner.NotifyVirtualGroupOperatorChanged(this);
                    }

                    return;
                }

                _owner.ApplyChipGroupValues(this, Values, normalized, pushUndo: true);
            }
        }

        public IReadOnlyList<NamedChoice> OperatorChoices => _operatorChoices;

        public bool CanRemove => Lines.Count > 0;

        public string GroupTitle
        {
            get
            {
                if (Op == CompareOp.Implicit)
                {
                    return Keyword == "Class" ? "默认类别匹配" : "包含匹配（默认）";
                }

                if (Op == CompareOp.Equal)
                {
                    return "精确匹配（==）";
                }

                if (Op == CompareOp.NotEqual)
                {
                    return "排除匹配（!=）";
                }

                return $"特殊比较（{OpSymbolText}）";
            }
        }

        public string CountText => Values.Count == 0 ? "待添加" : $"{Values.Count} 项";

        public string RawPreview => Lines.Count == 0
            ? "添加标签后自动写入模型"
            : string.Join("   |   ", Lines.Select(l => FilterWriter.FormatCondition(l, false)));

        public string GroupHint
        {
            get
            {
                var baseHint = Op switch
                {
                    CompareOp.NotEqual when Keyword == "BaseType" => "排除组（!=）：只排除这里的名称，不会影响上方精确/包含组。",
                    CompareOp.NotEqual => "排除类别（!=）：只排除本组类别，不影响其它类别组。",
                    CompareOp.Implicit when Keyword == "BaseType" => "包含组（无 ==）：基底名包含任一标签字符串即命中。",
                    CompareOp.Implicit => "默认类别组：部分名称也能匹配类别（如 Helmet 匹配 Helmets）。",
                    CompareOp.Equal when Keyword == "BaseType" => "精确组（==）：只命中完整名称一致的基底。",
                    _ => "精确类别组（==）：只命中完整类别名一致的物品。"
                };

                return Lines.Count > 1 ? $"{baseHint}（本组当前有 {Lines.Count} 行，编辑后合并为一行）" : baseHint;
            }
        }

        private string OpSymbolText => FilterCondition.OpSymbols[Op];

        public int AddValues(IEnumerable<string> newValues)
        {
            var merged = new List<string>(Values);
            var added = 0;
            foreach (var raw in newValues)
            {
                var value = raw?.Trim() ?? string.Empty;
                if (value.Length > 0 && merged.All(v => !v.Equals(value, StringComparison.OrdinalIgnoreCase)))
                {
                    merged.Add(value);
                    added++;
                }
            }

            if (added > 0)
            {
                _owner.ApplyChipGroupValues(this, merged, Operator, pushUndo: true);
            }

            return added;
        }

        public void SetValues(IEnumerable<string> values) =>
            _owner.ApplyChipGroupValues(this, values, Operator, pushUndo: true);

        public void RemoveValue(string value)
        {
            var remaining = Values.Where(v => !v.Equals(value, StringComparison.OrdinalIgnoreCase)).ToList();
            _owner.ApplyChipGroupValues(this, remaining, Operator, pushUndo: true);
        }

        public void Clear() => _owner.ApplyChipGroupValues(this, Array.Empty<string>(), Operator, pushUndo: true);

        private void NotifyDerivedChanged()
        {
            RaisePropertyChanged(nameof(Op), nameof(GroupTitle), nameof(GroupHint));
        }
    }

    /// <summary>稀有度单选开关项（普通 / 魔法 / 稀有 / 传奇）。</summary>
    public sealed class RarityToggleViewModel : ObservableObject
    {
        private readonly RarityGroupViewModel _group;
        private bool _isChecked;

        public RarityToggleViewModel(RarityGroupViewModel group, string value, string text, bool isChecked)
        {
            _group = group;
            Value = value;
            Text = text;
            _isChecked = isChecked;
        }

        public string Value { get; }

        public string Text { get; }

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (SetProperty(ref _isChecked, value))
                {
                    _group.OnOptionToggled();
                }
            }
        }

        public void SetCheckedSilently(bool value)
        {
            _isChecked = value;
            RaisePropertyChanged(nameof(IsChecked));
        }
    }

    /// <summary>一组相同比较符的稀有度条件：支持多选稀有度标签并保留比较符与多值写法。</summary>
    public sealed class RarityGroupViewModel : ObservableObject
    {
        private readonly RuleViewModel _owner;
        private readonly IReadOnlyList<NamedChoice> _operatorChoices;
        private string _operator;

        public RarityGroupViewModel(RuleViewModel owner, CompareOp op, IReadOnlyList<FilterCondition> lines, IReadOnlyList<string> values)
        {
            _owner = owner;
            Lines = lines;
            Values = values;
            _operator = FilterCondition.ToOperatorValue(op);

            var choices = new List<NamedChoice>(NamedChoice.RarityOperators);
            if (choices.All(c => c.Value != _operator))
            {
                choices.Add(new NamedChoice(_operator, FilterCondition.OpSymbols[op]));
            }

            _operatorChoices = choices;
            Options = FilterCatalog.Rarities
                .Select(r => new RarityToggleViewModel(this, r, FilterCatalog.RarityToChinese(r),
                    values.Contains(r, StringComparer.OrdinalIgnoreCase)))
                .ToList();
        }

        public IReadOnlyList<FilterCondition> Lines { get; }

        public IReadOnlyList<string> Values { get; }

        public IReadOnlyList<RarityToggleViewModel> Options { get; }

        public CompareOp Op => FilterCondition.FromOperatorValue(Operator);

        public string Operator
        {
            get => _operator;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? "Implicit" : value;
                if (normalized == _operator)
                {
                    return;
                }

                if (Lines.Count == 0)
                {
                    if (SetProperty(ref _operator, normalized))
                    {
                        NotifyDerivedChanged();
                    }

                    return;
                }

                _owner.ApplyRarityGroup(this, SelectedValues(), normalized, pushUndo: true);
            }
        }

        public IReadOnlyList<NamedChoice> OperatorChoices => _operatorChoices;

        public bool CanRemove => Lines.Count > 0;

        public string SummaryText => Lines.Count == 0
            ? "不限稀有度（勾选标签后写入 Rarity）"
            : string.Join("   |   ", Lines.Select(l => FilterWriter.FormatCondition(l, false)));

        public string Hint => Op switch
        {
            CompareOp.Implicit => "默认多值写法（如 Rarity Normal Magic）：命中勾选的任意稀有度。",
            CompareOp.Equal => "== 精确匹配勾选的稀有度。",
            CompareOp.NotEqual => "!= 排除勾选的稀有度，其余稀有度仍可命中。",
            _ => "区间比较：按当前比较符比较稀有度等级（如 > Magic 匹配稀有与传奇）。"
        };

        internal void OnOptionToggled() =>
            _owner.ApplyRarityGroup(this, SelectedValues(), Operator, pushUndo: true);

        public void Clear() => _owner.ApplyRarityGroup(this, Array.Empty<string>(), Operator, pushUndo: true);

        private List<string> SelectedValues()
        {
            // 固定按 Normal/Magic/Rare/Unique 顺序排列勾选项，同时保留文件中已有的非标准值不丢失。
            var result = Options.Where(o => o.IsChecked).Select(o => o.Value).ToList();
            foreach (var existing in Values)
            {
                if (!FilterCatalog.Rarities.Contains(existing, StringComparer.OrdinalIgnoreCase)
                    && result.All(r => !r.Equals(existing, StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add(existing);
                }
            }

            return result;
        }

        private void NotifyDerivedChanged() =>
            RaisePropertyChanged(nameof(Op), nameof(Hint));
    }

    /// <summary>“其他已收录条件”中的一条具体条件实例：布尔类给三态下拉，其余给单条指令文本编辑，均可单独移除。</summary>
    public sealed class OtherConditionItemViewModel : ObservableObject
    {
        private readonly RuleViewModel _owner;
        private bool _isEditing;
        private string _editText;
        private string _editStatus = string.Empty;

        public OtherConditionItemViewModel(RuleViewModel owner, FilterCondition target, bool isQuickBoolean)
        {
            _owner = owner;
            Target = target;
            IsQuickBoolean = isQuickBoolean;
            Keyword = target.Keyword;
            ChineseName = FilterCatalog.ChineseOfCondition(target.Keyword);
            Description = target.Definition?.Description ?? string.Empty;
            RawText = FilterWriter.FormatCondition(target, false);
            _editText = RawText;
        }

        public RuleViewModel Owner => _owner;

        public FilterCondition Target { get; }

        public string Keyword { get; }

        public string ChineseName { get; }

        public string Description { get; }

        public string RawText { get; }

        public bool IsQuickBoolean { get; }

        public IReadOnlyList<NamedChoice> QuickChoices => NamedChoice.RemoveBoolChoices;

        public string QuickValue
        {
            get => Target.Values.Count == 0 ? string.Empty : Target.FirstValue;
            set => _owner.ApplyOtherConditionBoolean(this, value);
        }

        public bool IsEditing
        {
            get => _isEditing;
            set => SetProperty(ref _isEditing, value);
        }

        public string EditText
        {
            get => _editText;
            set => SetProperty(ref _editText, value ?? string.Empty);
        }

        public string EditStatus
        {
            get => _editStatus;
            set => SetProperty(ref _editStatus, value ?? string.Empty);
        }

        public void BeginEdit()
        {
            EditText = RawText;
            EditStatus = string.Empty;
            IsEditing = true;
        }

        public void CancelEdit() => IsEditing = false;
    }

    /// <summary>“其他动作”中的一条具体动作实例：支持编辑该行指令参数文本与按实例移除（Continue 由专用开关控制）。</summary>
    public sealed class OtherActionItemViewModel : ObservableObject
    {
        private bool _isEditing;
        private string _editText;
        private string _editStatus = string.Empty;

        public OtherActionItemViewModel(RuleViewModel owner, FilterAction target)
        {
            Owner = owner;
            Target = target;
            Keyword = target.Keyword;
            ChineseName = FilterCatalog.ChineseOfAction(target.Keyword);
            Hint = target.Definition?.Hint ?? string.Empty;
            RawText = FilterWriter.FormatAction(target);
            _editText = RawText;
        }

        public RuleViewModel Owner { get; }

        public FilterAction Target { get; }

        public string Keyword { get; }

        public string ChineseName { get; }

        public string Hint { get; }

        public string RawText { get; }

        public bool IsEditing
        {
            get => _isEditing;
            set => SetProperty(ref _isEditing, value);
        }

        public string EditText
        {
            get => _editText;
            set => SetProperty(ref _editText, value ?? string.Empty);
        }

        public string EditStatus
        {
            get => _editStatus;
            set => SetProperty(ref _editStatus, value ?? string.Empty);
        }

        public void BeginEdit()
        {
            EditText = RawText;
            EditStatus = string.Empty;
            IsEditing = true;
        }

        public void CancelEdit() => IsEditing = false;
    }
}
