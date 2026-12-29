using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>
    /// 单条规则的视图模型：中文摘要、条件（物品中文标签 / 数值 / 布尔）、外观与音效。
    /// </summary>
    public sealed partial class RuleViewModel : PaneEntry
    {
        private static readonly string[] NumericKeywords =
        {
            "ItemLevel", "DropLevel", "AreaLevel", "GemLevel", "StackSize", "Quality",
            "BaseArmour", "BaseEvasion", "BaseEnergyShield", "WaystoneTier", "MapTier",
            "LinkedSockets", "Height", "Width", "UnidentifiedItemTier"
        };

        private static readonly string[] BooleanKeywords =
        {
            "Corrupted", "Identified", "Mirrored", "AnyEnchantment"
        };

        private static readonly HashSet<string> ManagedKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            "Class", "BaseType", "Rarity"
        };

        private readonly ItemDatabase _database;
        private bool _updating;
        private bool _preferredBaseTypeExact = true;

        public RuleViewModel(FilterRule model, ItemDatabase database, bool showChinese)
        {
            Model = model;
            _database = database;
            ShowChinese = showChinese;
            _preferredBaseTypeExact = Model.FindConditions("BaseType").FirstOrDefault() is not { } firstBase
                                      || firstBase.Op == CompareOp.Equal;

            // 初始化子视图模型时不要触发写回
            _updating = true;
            try
            {
                foreach (var keyword in NumericKeywords)
                {
                    Numerics.Add(CreateNumeric(keyword));
                }

                foreach (var keyword in BooleanKeywords)
                {
                    Booleans.Add(CreateBoolean(keyword));
                }
            }
            finally
            {
                _updating = false;
            }

            RebuildChips();
            RebuildOtherConditions();
        }

        public override bool IsSelectableRule => true;

        public FilterRule Model { get; }

        public event EventHandler? Changed;

        /// <summary>编辑前触发，用于压入撤销栈；参数表示是否合并连续输入（如打字）。</summary>
        public Action<bool>? BeforeEdit { get; set; }

        public bool ShowChinese { get; private set; }

        /// <summary>兼容旧绑定保留；比较符有实际语义差异，写回时始终保留，不再删除。</summary>
        public bool NormalizeOperators { get; set; }

        /// <summary>当前过滤器文件路径，用于解析音效相对路径。</summary>
        public string? FilterFilePath { get; private set; }

        /// <summary>设置里的音效根目录，用于解析音效相对路径。</summary>
        public string? SoundRootDirectory { get; private set; }

        public string Title { get; set; } = string.Empty;

        /// <summary>所属分组标题（仅用于搜索匹配与提示，不写入文件）。</summary>
        public string SectionTitle { get; set; } = string.Empty;

        public void UpdateTitle(string value)
        {
            Title = value ?? string.Empty;
            Model.Title = Title;
            RaisePropertyChanged(nameof(Title), nameof(Headline), nameof(CardToolTip), nameof(PreviewGroundText));
        }

        public void SetFilePath(string? path)
        {
            if (FilterFilePath == path)
            {
                return;
            }

            FilterFilePath = path;
            RaisePropertyChanged(nameof(SoundStatus));
        }

        public void SetSoundRoot(string? root)
        {
            if (SoundRootDirectory == root)
            {
                return;
            }

            SoundRootDirectory = root;
            RaisePropertyChanged(nameof(SoundStatus));
        }

        public bool IsShow => Model.IsShow;

        public bool IsDisabled => Model.IsDisabled;

        public string BadgeText => Model.IsDisabled ? "已停用" : Model.IsShow ? "显示" : "隐藏";

        public string BadgeColor => Model.IsDisabled ? "#6B6156" : Model.IsShow ? "#3E8E63" : "#B23A3A";

        public string StatusText => Model.IsDisabled ? "已停用（注释，不参与匹配）" : Model.IsShow ? "游戏内显示（Show）" : "游戏内隐藏（Hide）";

        /// <summary>三态选择：Show（显示）/ Hide（隐藏）/ Disabled（注释停用）。</summary>
        public string MatchMode
        {
            get => Model.IsDisabled ? "Disabled" : Model.IsShow ? "Show" : "Hide";
            set
            {
                var targetShow = value != "Hide";
                var targetDisabled = value == "Disabled";
                if (Model.IsDisabled == targetDisabled && Model.IsShow == targetShow)
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                Model.IsDisabled = targetDisabled;
                Model.IsShow = targetShow;
                Model.MarkModified();
                NotifyRuleStateChanged();
                OnChanged();
            }
        }

        /// <summary>绑定用：是否显示（Show 且未停用）。</summary>
        public bool ShowEnabled
        {
            get => Model.IsShow && !Model.IsDisabled;
            set => SetShow(value);
        }

        /// <summary>绑定用：是否停用（整块注释）。</summary>
        public bool DisabledEnabled
        {
            get => Model.IsDisabled;
            set => SetDisabled(value);
        }

        public ObservableCollection<ItemChipViewModel> ItemChips { get; } = new();

        public ObservableCollection<ItemChipViewModel> ClassChips { get; } = new();

        public ObservableCollection<NumericConditionViewModel> Numerics { get; } = new();

        public ObservableCollection<BooleanConditionViewModel> Booleans { get; } = new();

        public ObservableCollection<string> OtherConditions { get; } = new();

        public ObservableCollection<ExtraLineItemViewModel> ExtraLineItems { get; } = new();

        public ObservableCollection<string> OtherActions { get; } = new();

        public bool HasItemChips => ItemChips.Count > 0;

        public bool HasClassChips => ClassChips.Count > 0;

        public bool HasOtherConditions => OtherConditions.Count > 0;

        public bool HasExtraLines => ExtraLineItems.Count > 0;

        public bool HasOtherActions => OtherActions.Count > 0;

        /// <summary>是否存在未写入模型的非法输入草稿（保存前提示用户）。</summary>
        public bool HasInvalidEditorInput =>
            _hasFontSizeError || _hasVolumeError || _hasBuiltinSoundIdError || _hasBuiltinSoundVolumeError || Numerics.Any(n => n.HasError);

        /// <summary>列表里的主标题：优先显示物品中文名。</summary>
        public string Headline
        {
            get
            {
                if (ItemChips.Count > 0)
                {
                    var names = string.Join("、", ItemChips.Take(3).Select(c => c.Display));
                    return ItemChips.Count > 3 ? $"{names} 等 {ItemChips.Count} 项" : names;
                }

                if (ClassChips.Count > 0)
                {
                    var names = string.Join("、", ClassChips.Take(2).Select(c => c.Display));
                    return ClassChips.Count > 2 ? $"{names} 等 {ClassChips.Count} 类" : names;
                }

                return !string.IsNullOrWhiteSpace(Title)
                    ? Title
                    : Model.IsShow ? "未命名规则" : "隐藏规则";
            }
        }

        /// <summary>列表里的副标题：类别 + 稀有度 + 关键数值/状态条件（避免同组规则长得一模一样）。</summary>
        public string Subline
        {
            get
            {
                var parts = new List<string>();
                if (ItemChips.Count > 0 && ClassChips.Count > 0)
                {
                    parts.Add(ClassChips.Count > 1 ? $"{ClassChips[0].Display} 等类" : ClassChips[0].Display);
                }

                var rarity = Model.FindCondition("Rarity")?.FirstValue;
                if (!string.IsNullOrEmpty(rarity))
                {
                    parts.Add(FilterCatalog.RarityToChinese(rarity!));
                }

                foreach (var n in Numerics.Where(n => n.IsEnabled && !n.HasError))
                {
                    var op = n.Operator == "Implicit" ? string.Empty : n.Operator == "==" ? "=" : n.Operator;
                    parts.Add($"{ShortNumericName(n.Keyword)}{op}{n.ValueText}");
                }

                foreach (var b in Booleans.Where(b => b.Value.Length > 0))
                {
                    parts.Add(ShortBooleanText(b.Keyword, b.Value));
                }

                var extra = Model.Conditions.Count(c => !ManagedKeywords.Contains(c.Keyword)
                    && !NumericKeywords.Contains(c.Keyword, StringComparer.OrdinalIgnoreCase)
                    && !BooleanKeywords.Contains(c.Keyword, StringComparer.OrdinalIgnoreCase))
                    + Model.EffectiveExtraStatements().Count();
                if (extra > 0)
                {
                    parts.Add($"{extra} 项额外条件/原始行");
                }

                if (Model.IsDisabled)
                {
                    parts.Add("已停用");
                }

                return parts.Count == 0 ? "无附加条件" : string.Join(" · ", parts);
            }
        }

        public string CardToolTip
        {
            get
            {
                var lines = new List<string> { Headline };
                if (!string.IsNullOrWhiteSpace(Title) && Title != Headline)
                {
                    lines.Add($"注释：{Title}");
                }

                lines.Add(Subline);
                if (!string.IsNullOrWhiteSpace(SectionTitle))
                {
                    lines.Add($"分组：{SectionTitle}");
                }

                lines.Add("右键可调整顺序 / 复制 / 启停 / 删除");
                return string.Join("\n", lines);
            }
        }

        private static string ShortNumericName(string keyword) => keyword switch
        {
            "ItemLevel" => "物等",
            "DropLevel" => "掉落级",
            "AreaLevel" => "区域",
            "GemLevel" => "宝石级",
            "StackSize" => "堆叠",
            "Quality" => "品质",
            "BaseArmour" => "基甲",
            "BaseEvasion" => "基闪",
            "BaseEnergyShield" => "基盾",
            "WaystoneTier" => "引路石",
            "MapTier" => "图阶",
            "LinkedSockets" => "连孔",
            "Height" => "高",
            "Width" => "宽",
            "UnidentifiedItemTier" => "未鉴定阶",
            _ => FilterCatalog.ChineseOfCondition(keyword)
        };

        private static string ShortBooleanText(string keyword, string value)
        {
            var isTrue = value.Equals("True", StringComparison.OrdinalIgnoreCase);
            return keyword switch
            {
                "Corrupted" => isTrue ? "已腐化" : "未腐化",
                "Identified" => isTrue ? "已鉴定" : "未鉴定",
                "Mirrored" => isTrue ? "已镜像" : "未镜像",
                "AnyEnchantment" => isTrue ? "有附魔" : "无附魔",
                _ => FilterCatalog.ChineseOfCondition(keyword) + (isTrue ? "是" : "否")
            };
        }

        // ==================== 基础 ====================

        public void SetShow(bool isShow)
        {
            if (Model.IsShow == isShow && !Model.IsDisabled)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.IsDisabled = false;
            Model.IsShow = isShow;
            Model.MarkModified();
            NotifyRuleStateChanged();
            OnChanged();
        }

        public void SetDisabled(bool disabled)
        {
            if (Model.IsDisabled == disabled)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.IsDisabled = disabled;
            Model.MarkModified();
            NotifyRuleStateChanged();
            OnChanged();
        }

        public bool IsModeShow
        {
            get => MatchMode == "Show";
            set
            {
                if (value)
                {
                    MatchMode = "Show";
                }
            }
        }

        public bool IsModeHide
        {
            get => MatchMode == "Hide";
            set
            {
                if (value)
                {
                    MatchMode = "Hide";
                }
            }
        }

        public bool IsModeDisabled
        {
            get => MatchMode == "Disabled";
            set
            {
                if (value)
                {
                    MatchMode = "Disabled";
                }
            }
        }

        private void NotifyRuleStateChanged()
        {
            RaisePropertyChanged(nameof(IsShow), nameof(IsDisabled), nameof(ShowEnabled), nameof(DisabledEnabled),
                nameof(MatchMode), nameof(IsModeShow), nameof(IsModeHide), nameof(IsModeDisabled),
                nameof(BadgeText), nameof(BadgeColor), nameof(StatusText),
                nameof(Subline), nameof(Headline), nameof(CardToolTip));
        }

        // ==================== 稀有度 ====================

        public string RarityValue
        {
            get => Model.FindCondition("Rarity")?.FirstValue ?? string.Empty;
            set
            {
                if (RarityValue == (value ?? string.Empty))
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                Model.SetConditionValue("Rarity", value);
                RaisePropertyChanged(nameof(RarityValue), nameof(Subline), nameof(UniqueHitSummary),
                    nameof(HasUniqueHits), nameof(CardToolTip));
                OnChanged();
            }
        }

        public IReadOnlyList<NamedChoice> RarityChoices => NamedChoice.Rarities;

        // ==================== 物品 / 类别 ====================

        /// <summary>BaseType 是否精确匹配（==）；只影响新建 BaseType 或 Implicit/Equal 切换，绝不覆盖 != 等比较符。</summary>
        public bool BaseTypeExact
        {
            get => _preferredBaseTypeExact;
            set
            {
                if (!CanToggleBaseTypeExact || _preferredBaseTypeExact == value)
                {
                    RaisePropertyChanged(nameof(BaseTypeExact));
                    return;
                }

                BeforeEdit?.Invoke(false);
                _preferredBaseTypeExact = value;
                var changed = false;
                foreach (var c in Model.FindConditions("BaseType"))
                {
                    if (c.Op is not (CompareOp.Implicit or CompareOp.Equal))
                    {
                        continue;
                    }

                    c.Op = value ? CompareOp.Equal : CompareOp.Implicit;
                    changed = true;
                }

                if (changed)
                {
                    Model.MarkModified();
                }

                RaisePropertyChanged(nameof(BaseTypeExact), nameof(BaseTypeMatchHint), nameof(Subline), nameof(CardToolTip));
                OnChanged();
            }
        }

        public bool CanToggleBaseTypeExact =>
            Model.FindConditions("BaseType").All(c => c.Op is CompareOp.Implicit or CompareOp.Equal);

        public string BaseTypeMatchHint
        {
            get
            {
                var bases = Model.FindConditions("BaseType").ToList();
                if (bases.Any(c => c.Op == CompareOp.NotEqual))
                {
                    return "当前含 != 排除匹配：增删物品标签会保留 != 比较符；精确/包含开关已锁定以防误改排除语义。";
                }

                if (bases.Any(c => c.Op is not (CompareOp.Implicit or CompareOp.Equal)))
                {
                    return "当前含特殊比较符：增删标签保留原比较符；精确/包含开关已锁定。";
                }

                return _preferredBaseTypeExact
                    ? "精确匹配 ==：只命中完整名称一致的基底（推荐，避免误匹配）"
                    : "包含匹配（无 ==）：基底名只要包含该字符串就会命中";
            }
        }

        private List<string> GetAllConditionValues(string keyword) =>
            Model.FindConditions(keyword)
                .SelectMany(c => c.Values)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        public int AddItems(IEnumerable<ItemEntry> entries)
        {
            var values = GetAllConditionValues("BaseType");
            var before = values.Count;
            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.NameEn)
                    && values.All(v => !v.Equals(entry.NameEn, StringComparison.OrdinalIgnoreCase)))
                {
                    values.Add(entry.NameEn);
                }
            }

            var added = values.Count - before;
            if (added == 0)
            {
                return 0;
            }

            var hadBaseType = Model.FindCondition("BaseType") != null;
            BeforeEdit?.Invoke(false);
            Model.SetConditionValues("BaseType", values);
            if (!hadBaseType && Model.FindCondition("BaseType") is { } newCond)
            {
                newCond.Op = _preferredBaseTypeExact ? CompareOp.Equal : CompareOp.Implicit;
            }

            Model.MarkModified();
            RebuildChips();
            OnChanged();
            return added;
        }

        public void ReplaceItems(IEnumerable<string> itemNamesEn)
        {
            var values = itemNamesEn.Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var hadBaseType = Model.FindCondition("BaseType") != null;
            BeforeEdit?.Invoke(false);
            Model.SetConditionValues("BaseType", values);
            if (!hadBaseType && values.Count > 0 && Model.FindCondition("BaseType") is { } newCond)
            {
                newCond.Op = _preferredBaseTypeExact ? CompareOp.Equal : CompareOp.Implicit;
            }

            Model.MarkModified();
            RebuildChips();
            OnChanged();
        }

        public void RemoveItem(string nameEn)
        {
            var all = GetAllConditionValues("BaseType");
            var values = all.Where(v => !v.Equals(nameEn, StringComparison.OrdinalIgnoreCase)).ToList();
            if (values.Count == all.Count)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.SetConditionValues("BaseType", values);
            Model.MarkModified();
            RebuildChips();
            OnChanged();
        }

        public int AddClasses(IEnumerable<string> classNames)
        {
            var values = GetAllConditionValues("Class");
            var before = values.Count;
            foreach (var name in classNames)
            {
                if (!string.IsNullOrWhiteSpace(name)
                    && values.All(v => !v.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    values.Add(name);
                }
            }

            var added = values.Count - before;
            if (added == 0)
            {
                return 0;
            }

            BeforeEdit?.Invoke(false);
            Model.SetConditionValues("Class", values);
            Model.MarkModified();
            RebuildChips();
            OnChanged();
            return added;
        }

        public void ReplaceClasses(IEnumerable<string> classNames)
        {
            BeforeEdit?.Invoke(false);
            Model.SetConditionValues("Class", classNames);
            Model.MarkModified();
            RebuildChips();
            OnChanged();
        }

        public void RemoveClass(string nameEn)
        {
            var all = GetAllConditionValues("Class");
            var values = all.Where(v => !v.Equals(nameEn, StringComparison.OrdinalIgnoreCase)).ToList();
            if (values.Count == all.Count)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.SetConditionValues("Class", values);
            Model.MarkModified();
            RebuildChips();
            OnChanged();
        }

        public void AddUniques(IEnumerable<UniqueEntry> uniques)
        {
            var list = uniques.ToList();
            if (list.Count == 0)
            {
                return;
            }

            var bases = list.Select(u => u.BaseEn)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (bases.Count == 0)
            {
                return;
            }

            var values = GetAllConditionValues("BaseType");
            var addedBase = false;
            foreach (var baseName in bases)
            {
                if (values.All(v => !v.Equals(baseName, StringComparison.OrdinalIgnoreCase)))
                {
                    values.Add(baseName);
                    addedBase = true;
                }
            }

            var rarityChanged = !string.Equals(RarityValue, "Unique", StringComparison.OrdinalIgnoreCase);
            if (!addedBase && !rarityChanged)
            {
                return;
            }

            var hadBaseType = Model.FindCondition("BaseType") != null;
            BeforeEdit?.Invoke(false);
            Model.SetConditionValue("Rarity", "Unique");
            if (addedBase)
            {
                Model.SetConditionValues("BaseType", values);
                if (!hadBaseType && Model.FindCondition("BaseType") is { } newCond)
                {
                    newCond.Op = _preferredBaseTypeExact ? CompareOp.Equal : CompareOp.Implicit;
                }
            }

            RebuildChips();
            RaisePropertyChanged(nameof(RarityValue), nameof(Subline), nameof(Headline),
                nameof(UniqueHitSummary), nameof(HasUniqueHits), nameof(CardToolTip));
            OnChanged();
        }

        public IReadOnlyList<UniqueEntry> CoveredUniques
        {
            get
            {
                if (!string.Equals(RarityValue, "Unique", StringComparison.OrdinalIgnoreCase))
                {
                    return Array.Empty<UniqueEntry>();
                }

                var bases = GetAllConditionValues("BaseType");
                return bases.Count == 0 ? Array.Empty<UniqueEntry>() : _database.UniquesForBases(bases);
            }
        }

        public bool HasUniqueHits => CoveredUniques.Count > 0;

        public string UniqueHitSummary
        {
            get
            {
                var list = CoveredUniques;
                if (list.Count == 0)
                {
                    return string.Empty;
                }

                var names = string.Join("、", list.Take(8).Select(u => u.NameCn));
                var tail = list.Count > 8 ? $" 等 {list.Count} 件" : $"（共 {list.Count} 件）";
                return $"传奇稀有度 + 当前基底会命中：{names}{tail}";
            }
        }

        private void RebuildChips()
        {
            ItemChips.Clear();
            foreach (var value in GetAllConditionValues("BaseType"))
            {
                ItemChips.Add(new ItemChipViewModel(_database.Lookup(value), ShowChinese));
            }

            ClassChips.Clear();
            foreach (var value in GetAllConditionValues("Class"))
            {
                var entry = new ItemEntry(value, _database.ChineseClassName(value), value, _database.ChineseClassName(value));
                ClassChips.Add(new ItemChipViewModel(entry, ShowChinese));
            }

            RaisePropertyChanged(nameof(HasItemChips), nameof(HasClassChips), nameof(Headline), nameof(Subline),
                nameof(CardToolTip), nameof(UniqueHitSummary), nameof(HasUniqueHits),
                nameof(BaseTypeExact), nameof(CanToggleBaseTypeExact), nameof(BaseTypeMatchHint));
            NotifyPreviewChanged();
        }

        private static readonly HashSet<string> UiManagedActionKeywords = new(StringComparer.OrdinalIgnoreCase)
        {
            "SetBorderColor", "SetBackgroundColor", "SetTextColor", "SetFontSize", "PlayEffect", "MinimapIcon",
            "CustomAlertSound", "CustomAlertSoundOptional", "PlayAlertSound", "DisableDropSound"
        };

        private void RebuildOtherConditions()
        {
            OtherConditions.Clear();
            foreach (var condition in Model.Conditions)
            {
                if (ManagedKeywords.Contains(condition.Keyword)
                    || NumericKeywords.Contains(condition.Keyword, StringComparer.OrdinalIgnoreCase)
                    || BooleanKeywords.Contains(condition.Keyword, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var op = condition.Op == CompareOp.Implicit ? string.Empty : condition.OpSymbol + " ";
                var values = string.Join("、", condition.Values.Select(v =>
                    v.Equals("True", StringComparison.OrdinalIgnoreCase) ? "是" :
                    v.Equals("False", StringComparison.OrdinalIgnoreCase) ? "否" : v));
                OtherConditions.Add($"{FilterCatalog.ChineseOfCondition(condition.Keyword)}：{op}{values}");
            }

            ExtraLineItems.Clear();
            for (var i = 0; i < Model.ExtraLines.Count; i++)
            {
                var extra = Model.ExtraLines[i];
                if (extra.StartsWith(FilterParser.BlankBodyLinePrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                ExtraLineItems.Add(new ExtraLineItemViewModel(i, extra.Trim()));
            }

            OtherActions.Clear();
            foreach (var action in Model.Actions)
            {
                if (UiManagedActionKeywords.Contains(action.Keyword))
                {
                    continue;
                }

                var args = string.Join(" ", action.Args);
                var label = FilterCatalog.ChineseOfAction(action.Keyword);
                var hint = action.Definition?.Hint;
                var text = string.IsNullOrWhiteSpace(args) ? label : $"{label} {args}";
                OtherActions.Add(string.IsNullOrWhiteSpace(hint) ? text : $"{text} — {hint}");
            }

            RaisePropertyChanged(nameof(HasOtherConditions), nameof(HasExtraLines), nameof(HasOtherActions), nameof(Subline));
        }

        public void RemoveExtraLine(int extraLinesIndex)
        {
            if (extraLinesIndex < 0 || extraLinesIndex >= Model.ExtraLines.Count)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.RemoveExtraLineAt(extraLinesIndex);
            RebuildOtherConditions();
            OnChanged();
        }

        /// <summary>外部追加条件/动作后，重新同步子编辑控件的状态而不触发写回。</summary>
        public void ReloadFromModel()
        {
            _updating = true;
            try
            {
                foreach (var vm in Numerics)
                {
                    var cond = Model.FindCondition(vm.Keyword);
                    vm.IsEnabled = cond != null;
                    vm.Operator = cond == null ? ">="
                        : (cond.Op == CompareOp.Implicit ? "Implicit" : cond.OpSymbol);
                    vm.ValueText = cond?.FirstValue ?? string.Empty;
                    vm.HasError = false;
                }

                foreach (var vm in Booleans)
                {
                    vm.Value = Model.FindCondition(vm.Keyword)?.FirstValue ?? string.Empty;
                }
            }
            finally
            {
                _updating = false;
            }

            _preferredBaseTypeExact = Model.FindConditions("BaseType").FirstOrDefault() is not { } firstBase
                                      || firstBase.Op == CompareOp.Equal;
            RaisePropertyChanged(nameof(BaseTypeExact), nameof(BaseTypeMatchHint), nameof(RarityValue));
            RebuildChips();
            RebuildOtherConditions();
            NotifyAppearancePropertiesChanged();
            NotifyRuleStateChanged();
        }

        /// <summary>在条件页底部直接输入一条已知条件指令（例如 Sockets >= 3）。</summary>
        public bool TryAddConditionLine(string? text, out string message) =>
            TryAddLine(text, allowUnknown: false, out message);

        /// <summary>添加一行指令；allowUnknown 为 true 时允许追加界面/目录尚未收录的新版本原始行。</summary>
        public bool TryAddLine(string? text, bool allowUnknown, out string message)
        {
            var trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                message = "请输入条件指令，例如 Sockets >= 3 或 HasExplicitMod ...。";
                return false;
            }

            if (trimmed.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                message = "每次只能添加一行指令。";
                return false;
            }

            var snippet = FilterParser.Parse($"Show\n    {trimmed}\n", null);
            var parsed = snippet.Rules.FirstOrDefault();
            var extraLines = parsed?.ExtraLines.Where(e => !e.StartsWith(FilterParser.BlankBodyLinePrefix, StringComparison.Ordinal)).ToList()
                             ?? new List<string>();
            var hasStructured = parsed != null && (parsed.Conditions.Count > 0 || parsed.Actions.Count > 0);

            if (parsed == null || (!hasStructured && (!allowUnknown || extraLines.Count == 0)))
            {
                message = allowUnknown
                    ? "请输入有效的英文指令行（注释请使用上方规则标题编辑框）。"
                    : "未识别的关键字。若是新版本新增指令，可勾选「允许未收录原始行」后再添加。";
                return false;
            }

            BeforeEdit?.Invoke(false);
            if (hasStructured)
            {
                foreach (var c in parsed.Conditions)
                {
                    Model.AddCondition(c.Clone());
                }

                foreach (var a in parsed.Actions)
                {
                    Model.AddAction(a.Clone());
                }
            }
            else
            {
                foreach (var extra in extraLines)
                {
                    Model.AddExtraLine(extra);
                }
            }

            Model.MarkModified();
            ReloadFromModel();
            OnChanged();
            message = hasStructured ? "已添加指令。" : "已按原始行添加新版本指令（保存时原样写回）。";
            return true;
        }

        internal void SetShowChinese(bool show)
        {
            ShowChinese = show;
            foreach (var chip in ItemChips.Concat(ClassChips))
            {
                chip.ShowChinese = show;
                chip.RefreshDisplay();
            }

            RaisePropertyChanged(nameof(Headline), nameof(Subline), nameof(CardToolTip));
            NotifyPreviewChanged();
        }

        // ==================== 数值条件 ====================

        private NumericConditionViewModel CreateNumeric(string keyword)
        {
            var condition = Model.FindCondition(keyword);
            FilterCatalog.TryGetCondition(keyword, out var def);
            return new NumericConditionViewModel(this, keyword, FilterCatalog.ChineseOfCondition(keyword), def?.Description ?? "")
            {
                IsEnabled = condition != null,
                Operator = condition == null ? ">="
                    : (condition.Op == CompareOp.Implicit ? "Implicit" : condition.OpSymbol),
                ValueText = condition?.FirstValue ?? string.Empty
            };
        }

        internal void ApplyNumeric(NumericConditionViewModel vm, bool isTyping = false)
        {
            if (_updating)
            {
                return;
            }

            _updating = true;
            try
            {
                if (!vm.IsEnabled)
                {
                    vm.HasError = false;
                    if (Model.FindCondition(vm.Keyword) != null)
                    {
                        BeforeEdit?.Invoke(false);
                        Model.RemoveCondition(vm.Keyword);
                        RebuildOtherConditions();
                        RaisePropertyChanged(nameof(Subline), nameof(CardToolTip));
                        OnChanged();
                    }

                    return;
                }

                if (!int.TryParse(vm.ValueText, out var number))
                {
                    // 提示用户当前输入不合法，而不是静默忽略
                    vm.HasError = !string.IsNullOrWhiteSpace(vm.ValueText);
                    RaisePropertyChanged(nameof(HasInvalidEditorInput));
                    return;
                }

                vm.HasError = false;

                BeforeEdit?.Invoke(isTyping);
                var condition = Model.GetOrCreateCondition(vm.Keyword);
                condition.Op = vm.Operator == "Implicit" ? CompareOp.Implicit : FilterCondition.ParseOp(vm.Operator);
                condition.Values.Clear();
                condition.Values.Add(number.ToString());
                Model.MarkModified();
                RaisePropertyChanged(nameof(Subline), nameof(CardToolTip));
                OnChanged();
            }
            finally
            {
                _updating = false;
            }
        }

        // ==================== 布尔条件 ====================

        private BooleanConditionViewModel CreateBoolean(string keyword)
        {
            var condition = Model.FindCondition(keyword);
            FilterCatalog.TryGetCondition(keyword, out var def);
            return new BooleanConditionViewModel(this, keyword, FilterCatalog.ChineseOfCondition(keyword), def?.Description ?? "")
            {
                Value = condition?.FirstValue ?? string.Empty
            };
        }

        internal void ApplyBoolean(BooleanConditionViewModel vm)
        {
            if (_updating)
            {
                return;
            }

            _updating = true;
            try
            {
                if (string.IsNullOrEmpty(vm.Value))
                {
                    if (Model.FindCondition(vm.Keyword) != null)
                    {
                        BeforeEdit?.Invoke(false);
                        Model.RemoveCondition(vm.Keyword);
                        RebuildOtherConditions();
                        RaisePropertyChanged(nameof(Subline), nameof(CardToolTip));
                        OnChanged();
                    }

                    return;
                }

                BeforeEdit?.Invoke(false);
                var condition = Model.GetOrCreateCondition(vm.Keyword);
                condition.Op = CompareOp.Implicit;
                condition.Values.Clear();
                condition.Values.Add(vm.Value);
                Model.MarkModified();
                RaisePropertyChanged(nameof(Subline), nameof(CardToolTip));
                OnChanged();
            }
            finally
            {
                _updating = false;
            }
        }

        // ==================== 生成文本 ====================

        public string RuleText => string.Join(Environment.NewLine, FilterWriter.WriteRule(Model, false));

        public void RefreshText()
        {
            RaisePropertyChanged(nameof(RuleText));
        }

        private void OnChanged()
        {
            RaisePropertyChanged(nameof(HasInvalidEditorInput));
            RefreshText();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public sealed class ExtraLineItemViewModel
    {
        public ExtraLineItemViewModel(int extraLinesIndex, string text)
        {
            ExtraLinesIndex = extraLinesIndex;
            Text = text;
        }

        /// <summary>在 FilterRule.ExtraLines 中的原始索引。</summary>
        public int ExtraLinesIndex { get; }

        public string Text { get; }
    }
}
