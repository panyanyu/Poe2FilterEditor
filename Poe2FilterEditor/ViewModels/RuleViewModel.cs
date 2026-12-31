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

        /// <summary>物品标签的扁平并集（供预览摘要与兼容调用）；编辑器界面绑定 BaseTypeGroups 分组编辑。</summary>
        public ObservableCollection<ItemChipViewModel> ItemChips { get; } = new();

        /// <summary>类别标签的扁平并集；编辑器界面绑定 ClassGroups 分组编辑。</summary>
        public ObservableCollection<ItemChipViewModel> ClassChips { get; } = new();

        public ObservableCollection<RarityGroupViewModel> RarityGroups { get; } = new();

        public ObservableCollection<ConditionChipGroupViewModel> BaseTypeGroups { get; } = new();

        public ObservableCollection<ConditionChipGroupViewModel> ClassGroups { get; } = new();

        public ObservableCollection<NumericConditionViewModel> Numerics { get; } = new();

        public ObservableCollection<BooleanConditionViewModel> Booleans { get; } = new();

        public ObservableCollection<string> OtherConditions { get; } = new();

        public ObservableCollection<OtherConditionItemViewModel> OtherConditionItems { get; } = new();

        public ObservableCollection<ExtraLineItemViewModel> ExtraLineItems { get; } = new();

        /// <summary>兼容旧代码的字符串摘要（含 Continue）；界面绑定 OtherActionItems 与 ContinueEnabled。</summary>
        public ObservableCollection<string> OtherActions { get; } = new();

        public ObservableCollection<OtherActionItemViewModel> OtherActionItems { get; } = new();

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

                var raritySummary = BuildRaritySummary();
                if (!string.IsNullOrEmpty(raritySummary))
                {
                    parts.Add(raritySummary);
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

        /// <summary>兼容旧代码的单值访问器；界面使用 RarityGroups 多选标签，不再绑定此属性。</summary>
        public string RarityValue
        {
            get => Model.FindCondition("Rarity")?.FirstValue ?? string.Empty;
            set
            {
                var target = value ?? string.Empty;
                if (string.IsNullOrWhiteSpace(target))
                {
                    if (Model.FindCondition("Rarity") == null)
                    {
                        return;
                    }

                    BeforeEdit?.Invoke(false);
                    Model.RemoveCondition("Rarity");
                    RefreshConditionUi();
                    return;
                }

                if (Model.FindConditions("Rarity").Count() <= 1 && RarityValue == target)
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                var existing = Model.FindCondition("Rarity");
                if (existing == null)
                {
                    var created = new FilterCondition("Rarity", CompareOp.Implicit);
                    created.Values.Add(target);
                    Model.AddCondition(created);
                }
                else
                {
                    existing.Op = CompareOp.Implicit;
                    existing.Values.Clear();
                    existing.Values.Add(target);
                    foreach (var extra in Model.FindConditions("Rarity").Skip(1).ToList())
                    {
                        Model.RemoveConditionInstance(extra);
                    }

                    Model.MarkModified();
                }

                RefreshConditionUi();
            }
        }

        public IReadOnlyList<NamedChoice> RarityChoices => NamedChoice.Rarities;

        internal void ApplyRarityGroup(RarityGroupViewModel group, IReadOnlyList<string> values, string operatorValue, bool pushUndo)
        {
            if (_updating)
            {
                return;
            }

            if (pushUndo)
            {
                BeforeEdit?.Invoke(false);
            }

            var op = FilterCondition.FromOperatorValue(operatorValue);
            var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var liveLines = group.Lines.Where(l => Model.Conditions.Contains(l)).ToList();

            if (list.Count == 0)
            {
                // 只移除本组的行；若还有其它比较符的 Rarity 行会完整保留。
                foreach (var line in liveLines)
                {
                    Model.RemoveConditionInstance(line);
                }
            }
            else if (liveLines.Count == 0)
            {
                var created = new FilterCondition("Rarity", op);
                created.Values.AddRange(list);
                Model.AddCondition(created);
            }
            else
            {
                liveLines[0].Op = op;
                liveLines[0].Values.Clear();
                liveLines[0].Values.AddRange(list);
                foreach (var extra in liveLines.Skip(1).ToList())
                {
                    Model.RemoveConditionInstance(extra);
                }

                Model.MarkModified();
            }

            RefreshConditionUi();
        }

        private string BuildRaritySummary()
        {
            var conditions = Model.FindConditions("Rarity").ToList();
            if (conditions.Count == 0)
            {
                return string.Empty;
            }

            return string.Join(" & ", conditions.Select(c =>
            {
                var valuesText = string.Join("+", c.Values.Select(FilterCatalog.RarityToChinese));
                var prefix = c.Op switch
                {
                    CompareOp.NotEqual => "非",
                    CompareOp.GreaterOrEqual => "≥",
                    CompareOp.LessOrEqual => "≤",
                    CompareOp.Greater => ">",
                    CompareOp.Less => "<",
                    _ => string.Empty
                };
                return prefix + valuesText;
            }));
        }

        // ==================== 物品 / 类别 ====================

        /// <summary>BaseType 是否精确匹配（==）；兼容旧调用。分组界面使用各组独立的 Operator 下拉。</summary>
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

                RefreshConditionUi();
            }
        }

        public bool CanToggleBaseTypeExact =>
            Model.FindConditions("BaseType").All(c => c.Op is CompareOp.Implicit or CompareOp.Equal);

        public string BaseTypeMatchHint
        {
            get
            {
                var bases = Model.FindConditions("BaseType").ToList();
                if (bases.Count == 0)
                {
                    return "尚未设置物品名称：可在下方选择各组的比较符后添加物品。";
                }

                if (bases.Any(c => c.Op == CompareOp.NotEqual))
                {
                    return "含 != 排除组：排除组与精确/包含组分开显示，增删某组标签会保留 != 比较符且不串改其它组。";
                }

                if (bases.Any(c => c.Op is not (CompareOp.Implicit or CompareOp.Equal)))
                {
                    return "含特殊比较符分组：每组标签独立增删并保留原比较符。";
                }

                return "精确组（==）与包含组（默认）分开显示；用各组左侧下拉可切换该组比较符。";
            }
        }

        internal void NotifyVirtualGroupOperatorChanged(ConditionChipGroupViewModel group)
        {
            if (group.Keyword == "BaseType" && group.Op is CompareOp.Implicit or CompareOp.Equal)
            {
                _preferredBaseTypeExact = group.Op == CompareOp.Equal;
                RaisePropertyChanged(nameof(BaseTypeExact));
            }
        }

        internal void ApplyChipGroupValues(ConditionChipGroupViewModel group, IEnumerable<string> values, string operatorValue, bool pushUndo)
        {
            if (_updating)
            {
                return;
            }

            if (pushUndo)
            {
                BeforeEdit?.Invoke(false);
            }

            var op = FilterCondition.FromOperatorValue(operatorValue);
            var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var liveLines = group.Lines.Where(l => Model.Conditions.Contains(l)).ToList();

            if (list.Count == 0)
            {
                foreach (var line in liveLines)
                {
                    Model.RemoveConditionInstance(line);
                }
            }
            else if (liveLines.Count == 0)
            {
                var created = new FilterCondition(group.Keyword, op);
                created.Values.AddRange(list);
                Model.AddCondition(created);
            }
            else
            {
                // 只改本组对应的条件实例（保持原位、行尾注释与比较符），其它比较符的行绝不动。
                liveLines[0].Op = op;
                liveLines[0].Values.Clear();
                liveLines[0].Values.AddRange(list);
                foreach (var extra in liveLines.Skip(1).ToList())
                {
                    Model.RemoveConditionInstance(extra);
                }

                Model.MarkModified();
            }

            if (group.Keyword == "BaseType" && op is CompareOp.Implicit or CompareOp.Equal)
            {
                _preferredBaseTypeExact = op == CompareOp.Equal;
            }

            RefreshConditionUi();
        }

        private ConditionChipGroupViewModel? ResolveTargetGroup(string keyword)
        {
            var groups = keyword == "BaseType" ? BaseTypeGroups : ClassGroups;
            var real = groups.Where(g => g.Lines.Count > 0).ToList();
            if (real.Count == 0)
            {
                // 虚拟空组承载下一次添加。
                return groups.FirstOrDefault();
            }

            // 单组（即使是 !=）沿用该组算符；多组时默认写入正向组，不污染排除组。
            return real.FirstOrDefault(g => g.Op is CompareOp.Implicit or CompareOp.Equal) ?? real[0];
        }

        private int AddToPreferredGroup(string keyword, IEnumerable<string> values)
        {
            var target = ResolveTargetGroup(keyword);
            return target?.AddValues(values) ?? 0;
        }

        private void RemoveValuesFromKeyword(string keyword, string valueToRemove)
        {
            var groups = (keyword == "BaseType" ? BaseTypeGroups : ClassGroups)
                .Where(g => g.Lines.Count > 0 && g.Values.Contains(valueToRemove, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (groups.Count == 0)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            foreach (var group in groups)
            {
                var remaining = group.Values
                    .Where(v => !v.Equals(valueToRemove, StringComparison.OrdinalIgnoreCase)).ToList();
                var liveLines = group.Lines.Where(l => Model.Conditions.Contains(l)).ToList();
                if (remaining.Count == 0)
                {
                    foreach (var line in liveLines)
                    {
                        Model.RemoveConditionInstance(line);
                    }
                }
                else if (liveLines.Count > 0)
                {
                    liveLines[0].Values.Clear();
                    liveLines[0].Values.AddRange(remaining);
                    foreach (var extra in liveLines.Skip(1).ToList())
                    {
                        Model.RemoveConditionInstance(extra);
                    }

                    Model.MarkModified();
                }
            }

            RefreshConditionUi();
        }

        private void RefreshConditionUi()
        {
            RebuildChips();
            RebuildOtherConditions();
            RaisePropertyChanged(nameof(RarityValue), nameof(BaseTypeExact), nameof(CanToggleBaseTypeExact), nameof(BaseTypeMatchHint));
            OnChanged();
        }

        public int AddItems(IEnumerable<ItemEntry> entries) =>
            AddToPreferredGroup("BaseType", entries.Where(e => e != null).Select(e => e.NameEn));

        public void ReplaceItems(IEnumerable<string> itemNamesEn) =>
            ResolveTargetGroup("BaseType")?.SetValues(itemNamesEn);

        public void RemoveItem(string nameEn) => RemoveValuesFromKeyword("BaseType", nameEn);

        public int AddClasses(IEnumerable<string> classNames) =>
            AddToPreferredGroup("Class", classNames);

        public void ReplaceClasses(IEnumerable<string> classNames) =>
            ResolveTargetGroup("Class")?.SetValues(classNames);

        public void RemoveClass(string nameEn) => RemoveValuesFromKeyword("Class", nameEn);

        /// <summary>当前规则是否可以直接原地写入 Rarity Unique（无 Rarity，或已有 Rarity 均为纯 Unique）。</summary>
        public bool CanAddUniqueToCurrentRule
        {
            get
            {
                var rarity = Model.FindConditions("Rarity").ToList();
                return rarity.Count == 0 || rarity.All(c =>
                    c.Op is CompareOp.Implicit or CompareOp.Equal
                    && c.Values.Count > 0
                    && c.Values.All(v => v.Equals("Unique", StringComparison.OrdinalIgnoreCase)));
            }
        }

        /// <summary>原地给单条规则追加传奇基底（仅在 CanAddUniqueToCurrentRule 时安全；MainViewModel 对复杂稀有度会新建独立规则）。</summary>
        public void AddUniques(IEnumerable<UniqueEntry> uniques)
        {
            if (!CanAddUniqueToCurrentRule)
            {
                return;
            }

            var bases = uniques
                .Where(u => u != null && !string.IsNullOrWhiteSpace(u.BaseEn))
                .Select(u => u.BaseEn)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (bases.Count == 0)
            {
                return;
            }

            var targetBase = Model.FindConditions("BaseType").FirstOrDefault(c => c.Op is CompareOp.Implicit or CompareOp.Equal);
            var existingBaseValues = targetBase?.Values ?? new List<string>();
            var basesToAdd = bases.Where(b => existingBaseValues.All(v => !v.Equals(b, StringComparison.OrdinalIgnoreCase))).ToList();
            var rarityNeeded = Model.FindCondition("Rarity") == null;
            if (basesToAdd.Count == 0 && !rarityNeeded)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            if (rarityNeeded)
            {
                var rarity = new FilterCondition("Rarity", CompareOp.Implicit);
                rarity.Values.Add("Unique");
                Model.AddCondition(rarity);
            }

            if (basesToAdd.Count > 0)
            {
                if (targetBase == null)
                {
                    targetBase = new FilterCondition("BaseType", _preferredBaseTypeExact ? CompareOp.Equal : CompareOp.Implicit);
                    Model.AddCondition(targetBase);
                }

                foreach (var baseName in basesToAdd)
                {
                    targetBase.Values.Add(baseName);
                }
            }

            Model.MarkModified();
            RefreshConditionUi();
        }

        public IReadOnlyList<UniqueEntry> CoveredUniques
        {
            get
            {
                var rarity = Model.FindConditions("Rarity").ToList();
                if (rarity.Count == 0 || !rarity.All(RarityConditionAllowsUnique))
                {
                    return Array.Empty<UniqueEntry>();
                }

                var bases = Model.FindConditions("BaseType")
                    .Where(c => c.Op is CompareOp.Implicit or CompareOp.Equal)
                    .SelectMany(c => c.Values)
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return bases.Count == 0 ? Array.Empty<UniqueEntry>() : _database.UniquesForBases(bases);
            }
        }

        private static bool RarityConditionAllowsUnique(FilterCondition condition) => condition.Op switch
        {
            CompareOp.Implicit or CompareOp.Equal => condition.Values.Contains("Unique", StringComparer.OrdinalIgnoreCase),
            CompareOp.NotEqual => condition.Values.All(v => !v.Equals("Unique", StringComparison.OrdinalIgnoreCase)),
            CompareOp.GreaterOrEqual => condition.Values.Any(v => RarityRank(v) is >= 0 and <= 3),
            CompareOp.Greater => condition.Values.Any(v => RarityRank(v) is >= 0 and < 3),
            CompareOp.LessOrEqual => condition.Values.Any(v => RarityRank(v) == 3),
            _ => false
        };

        private static int RarityRank(string value)
        {
            for (var i = 0; i < FilterCatalog.Rarities.Length; i++)
            {
                if (FilterCatalog.Rarities[i].Equals(value, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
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
            BaseTypeGroups.Clear();
            foreach (var group in Model.FindConditions("BaseType").GroupBy(c => c.Op).ToList())
            {
                var lines = group.Cast<FilterCondition>().ToList();
                var values = lines.SelectMany(l => l.Values).Where(v => !string.IsNullOrWhiteSpace(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                BaseTypeGroups.Add(new ConditionChipGroupViewModel(this, "BaseType", group.Key, lines, values,
                    v => _database.Lookup(v), ShowChinese));
            }

            if (BaseTypeGroups.Count == 0)
            {
                BaseTypeGroups.Add(new ConditionChipGroupViewModel(this, "BaseType",
                    _preferredBaseTypeExact ? CompareOp.Equal : CompareOp.Implicit,
                    Array.Empty<FilterCondition>(), Array.Empty<string>(),
                    v => _database.Lookup(v), ShowChinese));
            }

            ClassGroups.Clear();
            foreach (var group in Model.FindConditions("Class").GroupBy(c => c.Op).ToList())
            {
                var lines = group.Cast<FilterCondition>().ToList();
                var values = lines.SelectMany(l => l.Values).Where(v => !string.IsNullOrWhiteSpace(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                ClassGroups.Add(new ConditionChipGroupViewModel(this, "Class", group.Key, lines, values,
                    v => new ItemEntry(v, _database.ChineseClassName(v), v, _database.ChineseClassName(v)), ShowChinese));
            }

            if (ClassGroups.Count == 0)
            {
                ClassGroups.Add(new ConditionChipGroupViewModel(this, "Class", CompareOp.Implicit,
                    Array.Empty<FilterCondition>(), Array.Empty<string>(),
                    v => new ItemEntry(v, _database.ChineseClassName(v), v, _database.ChineseClassName(v)), ShowChinese));
            }

            RarityGroups.Clear();
            foreach (var group in Model.FindConditions("Rarity").GroupBy(c => c.Op).ToList())
            {
                var lines = group.Cast<FilterCondition>().ToList();
                var values = lines.SelectMany(l => l.Values).Where(v => !string.IsNullOrWhiteSpace(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                RarityGroups.Add(new RarityGroupViewModel(this, group.Key, lines, values));
            }

            if (RarityGroups.Count == 0)
            {
                RarityGroups.Add(new RarityGroupViewModel(this, CompareOp.Implicit,
                    Array.Empty<FilterCondition>(), Array.Empty<string>()));
            }

            ItemChips.Clear();
            var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var chip in BaseTypeGroups.SelectMany(g => g.Chips))
            {
                if (seenItems.Add(chip.NameEn))
                {
                    ItemChips.Add(chip);
                }
            }

            ClassChips.Clear();
            var seenClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var chip in ClassGroups.SelectMany(g => g.Chips))
            {
                if (seenClasses.Add(chip.NameEn))
                {
                    ClassChips.Add(chip);
                }
            }

            RaisePropertyChanged(nameof(HasItemChips), nameof(HasClassChips), nameof(Headline), nameof(Subline),
                nameof(CardToolTip), nameof(UniqueHitSummary), nameof(HasUniqueHits),
                nameof(BaseTypeExact), nameof(CanToggleBaseTypeExact), nameof(BaseTypeMatchHint),
                nameof(BaseTypeGroups), nameof(ClassGroups), nameof(RarityGroups));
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
            OtherConditionItems.Clear();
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

                var isQuickBool = condition.Definition?.Kind == ConditionValueKind.Boolean
                    && condition.Op == CompareOp.Implicit
                    && (condition.Values.Count == 0
                        || (condition.Values.Count == 1 && (condition.FirstValue.Equals("True", StringComparison.OrdinalIgnoreCase)
                            || condition.FirstValue.Equals("False", StringComparison.OrdinalIgnoreCase))));
                OtherConditionItems.Add(new OtherConditionItemViewModel(this, condition, isQuickBool));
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
            OtherActionItems.Clear();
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

                // Continue 由属性面板顶部的专用开关控制，不重复出现在实例行列表中。
                if (!action.Keyword.Equals("Continue", StringComparison.OrdinalIgnoreCase))
                {
                    OtherActionItems.Add(new OtherActionItemViewModel(this, action));
                }
            }

            RaisePropertyChanged(nameof(HasOtherConditions), nameof(HasExtraLines), nameof(HasOtherActions),
                nameof(HasOtherActionItems), nameof(ContinueEnabled), nameof(Subline));
        }

        public bool HasOtherActionItems => OtherActionItems.Count > 0;

        public bool ContinueEnabled
        {
            get => Model.HasAction("Continue");
            set
            {
                if (_updating || value == ContinueEnabled)
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                if (value)
                {
                    Model.GetOrCreateAction("Continue");
                }
                else
                {
                    Model.RemoveAction("Continue");
                }

                Model.MarkModified();
                ReloadFromModel();
                OnChanged();
            }
        }

        internal void ApplyOtherConditionBoolean(OtherConditionItemViewModel item, string? value)
        {
            if (_updating || !Model.Conditions.Contains(item.Target))
            {
                return;
            }

            var normalized = value ?? string.Empty;
            if (item.QuickValue == normalized)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            if (normalized.Length == 0)
            {
                Model.RemoveConditionInstance(item.Target);
            }
            else
            {
                item.Target.Op = CompareOp.Implicit;
                item.Target.Values.Clear();
                item.Target.Values.Add(normalized);
                Model.MarkModified();
            }

            ReloadFromModel();
            OnChanged();
        }

        public void RemoveOtherConditionInstance(OtherConditionItemViewModel item)
        {
            if (item == null || !Model.Conditions.Contains(item.Target))
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.RemoveConditionInstance(item.Target);
            ReloadFromModel();
            OnChanged();
        }

        public void RemoveOtherActionInstance(OtherActionItemViewModel item)
        {
            if (item == null || !Model.Actions.Contains(item.Target))
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.RemoveActionInstance(item.Target);
            ReloadFromModel();
            OnChanged();
        }

        public bool TryUpdateOtherConditionInstance(OtherConditionItemViewModel item, string? text, out string message)
        {
            if (item == null || !Model.Conditions.Contains(item.Target))
            {
                message = "该条件已不存在，请刷新后再操作。";
                return false;
            }

            if (!TryParseSingleInstruction(text, out var parsedRule, out message) || parsedRule == null
                || parsedRule.Conditions.Count != 1 || parsedRule.Actions.Count != 0 || parsedRule.ExtraLines.Count != 0)
            {
                if (string.IsNullOrEmpty(message))
                {
                    message = "请输入恰好一条已收录的条件指令（例如 Sockets >= 5GGG），不能包含多条或未知关键字。";
                }

                return false;
            }

            var source = parsedRule.Conditions[0];
            var replacement = new FilterCondition(source.Keyword, source.Op);
            replacement.Values.AddRange(source.Values);
            replacement.InlineComment = source.HasInlineComment ? source.InlineComment : item.Target.InlineComment;
            replacement.HasInlineComment = source.HasInlineComment || item.Target.HasInlineComment;

            BeforeEdit?.Invoke(false);
            Model.ReplaceConditionInstance(item.Target, replacement);
            ReloadFromModel();
            OnChanged();
            message = "已更新该条件行（位置与原行尾注释已保留）。";
            return true;
        }

        public bool TryUpdateOtherActionInstance(OtherActionItemViewModel item, string? text, out string message)
        {
            if (item == null || !Model.Actions.Contains(item.Target))
            {
                message = "该动作已不存在，请刷新后再操作。";
                return false;
            }

            if (!TryParseSingleInstruction(text, out var parsedRule, out message) || parsedRule == null
                || parsedRule.Actions.Count != 1 || parsedRule.Conditions.Count != 0 || parsedRule.ExtraLines.Count != 0)
            {
                if (string.IsNullOrEmpty(message))
                {
                    message = "请输入恰好一条已收录的动作指令（例如 PlayAlertSoundPositional 6 80），不能包含多条或未知关键字。";
                }

                return false;
            }

            var source = parsedRule.Actions[0];
            var replacement = new FilterAction(source.Keyword);
            replacement.Args.AddRange(source.Args);
            replacement.InlineComment = source.HasInlineComment ? source.InlineComment : item.Target.InlineComment;
            replacement.HasInlineComment = source.HasInlineComment || item.Target.HasInlineComment;

            BeforeEdit?.Invoke(false);
            Model.ReplaceActionInstance(item.Target, replacement);
            ReloadFromModel();
            OnChanged();
            message = "已更新该动作行（位置与原行尾注释已保留）。";
            return true;
        }

        private static bool TryParseSingleInstruction(string? text, out FilterRule? parsedRule, out string message)
        {
            parsedRule = null;
            var trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0 || trimmed.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                message = "每次只能输入一行指令；如需删除该行请直接点「移除」。";
                return false;
            }

            var doc = FilterParser.Parse($"Show\n    {trimmed}\n", null);
            parsedRule = doc.Rules.FirstOrDefault();
            message = string.Empty;
            return true;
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
            foreach (var chip in BaseTypeGroups.SelectMany(g => g.Chips).Concat(ClassGroups.SelectMany(g => g.Chips)))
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
