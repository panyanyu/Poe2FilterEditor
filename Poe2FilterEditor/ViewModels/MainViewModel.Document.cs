using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>文档列表、预览、规则编辑与撤销重做。</summary>
    public sealed partial class MainViewModel
    {
        private sealed class RuleSegment
        {
            public SectionEntry? Section { get; init; }

            public List<(FilterRule Rule, string Title)> Rules { get; } = new();
        }

        // ==================== 列表 / 预览 ====================

        private void AfterDocumentReplaced()
        {
            _undo.Clear();
            _redo.Clear();
            _coalesceRule = null;
            RebuildEntries();
            RebuildPreview();
            Validate();
            RaisePropertyChanged(nameof(WindowTitle), nameof(FilePathText), nameof(FilePathShortText), nameof(FileName),
                nameof(RuleCount), nameof(RuleListHeader), nameof(IsDirty), nameof(StatusText), nameof(EncodingText),
                nameof(NewLineText), nameof(CanUndo), nameof(CanRedo), nameof(ToggleDisableLabel));
            RaiseCommandStates();
        }

        private List<RuleSegment> BuildSegments(out List<SectionEntry> allSections)
        {
            var segments = new List<RuleSegment>();
            allSections = new List<SectionEntry>();
            var current = new RuleSegment();
            segments.Add(current);

            var nodes = _document.Nodes;
            for (var i = 0; i < nodes.Count; i++)
            {
                switch (nodes[i])
                {
                    case CommentNode comment when comment.HasContent:
                    {
                        // 紧邻规则上方的单行注释视为「规则标题」，不再额外占一行金色分组标题
                        var isInlineRuleTitle = i + 1 < nodes.Count
                            && nodes[i + 1] is FilterRule
                            && comment.Lines.Count == 1;
                        if (isInlineRuleTitle)
                        {
                            continue;
                        }

                        var sec = new SectionEntry(ShortenSectionTitle(comment), comment.LineNumber)
                        {
                            IsExpanded = !_collapsedSections.Contains(comment.LineNumber)
                        };
                        allSections.Add(sec);
                        current = new RuleSegment { Section = sec };
                        segments.Add(current);
                        break;
                    }
                    case FilterRule rule:
                        current.Rules.Add((rule, ShortTitleOf(rule)));
                        break;
                }
            }

            return segments;
        }

        private static string ShortenSectionTitle(CommentNode comment)
        {
            var text = comment.Text;
            return text.Length > 110 ? text.Substring(0, 110) + "…" : text;
        }

        private string ShortTitleOf(FilterRule rule)
        {
            var index = _document.Nodes.IndexOf(rule);
            for (var i = index - 1; i >= 0; i--)
            {
                switch (_document.Nodes[i])
                {
                    case BlankNode:
                        continue;
                    case CommentNode comment:
                    {
                        var line = comment.Lines.LastOrDefault(l =>
                        {
                            var t = l.TrimStart('#').Trim();
                            return t.Length > 0 && !t.All(ch => ch is '=' or '-' or '*');
                        });
                        var text = line?.TrimStart('#').Trim() ?? string.Empty;
                        if (text.Length > 60)
                        {
                            text = text.Substring(0, 60) + "…";
                        }

                        return text;
                    }
                    default:
                        return string.Empty;
                }
            }

            return string.Empty;
        }

        private void RebuildEntries(int? preferredRuleOrdinal = null)
        {
            var previousModel = SelectedRule?.Model;
            var ordinal = preferredRuleOrdinal ?? (previousModel != null ? _document.Rules.ToList().IndexOf(previousModel) : -1);
            var query = SearchText.Trim();
            var searching = query.Length > 0;

            Entries.Clear();
            var segments = BuildSegments(out _);

            foreach (var seg in segments)
            {
                if (seg.Rules.Count == 0 && seg.Section == null)
                {
                    continue;
                }

                if (!searching && seg.Section != null)
                {
                    seg.Section.RuleCount = seg.Rules.Count;
                    Entries.Add(seg.Section);
                }

                var sectionTitle = seg.Section?.Title ?? string.Empty;
                foreach (var (rule, title) in seg.Rules)
                {
                    var vm = new RuleViewModel(rule, Database, Settings.ShowChineseNames)
                    {
                        Title = title,
                        SectionTitle = sectionTitle,
                        BeforeEdit = coalesce => PushUndo(coalesce)
                    };
                    vm.SetFilePath(_document.FilePath);
                    vm.SetSoundRoot(Settings.SoundRootDirectory);
                    vm.Changed += OnRuleChanged;

                    if (searching)
                    {
                        var matches = vm.Headline.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || vm.Subline.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || vm.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || sectionTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || (rule.HeaderComment?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                            || rule.Conditions.SelectMany(c => c.Values).Any(v => v.Contains(query, StringComparison.OrdinalIgnoreCase));
                        if (!matches)
                        {
                            continue;
                        }
                    }
                    else if (seg.Section != null && !seg.Section.IsExpanded)
                    {
                        continue;
                    }

                    Entries.Add(vm);
                }
            }

            // 恢复选中：优先同一模型引用；重解析（Undo/Redo）后按原规则序号恢复，避免跳回第一条规则
            var ruleVms = Entries.OfType<RuleViewModel>().ToList();
            RuleViewModel? restored = previousModel == null
                ? null
                : ruleVms.FirstOrDefault(v => ReferenceEquals(v.Model, previousModel));

            if (restored == null && ordinal >= 0 && ruleVms.Count > 0)
            {
                restored = ruleVms[Math.Min(ordinal, ruleVms.Count - 1)];
            }

            restored ??= ruleVms.FirstOrDefault();
            _selectedEntry = restored;

            RaisePropertyChanged(nameof(SelectedEntry), nameof(SelectedRule), nameof(HasSelection),
                nameof(SelectionTitle), nameof(RuleCount), nameof(RuleListHeader), nameof(ToggleDisableLabel));
            RaiseCommandStates();
        }

        /// <summary>点击分组标题折叠 / 展开其下规则。</summary>
        public void ToggleSectionExpanded(SectionEntry? section)
        {
            if (section == null)
            {
                return;
            }

            if (_collapsedSections.Contains(section.LineNumber))
            {
                _collapsedSections.Remove(section.LineNumber);
            }
            else
            {
                _collapsedSections.Add(section.LineNumber);
            }

            Settings.CollapsedSectionLines = _collapsedSections.ToList();
            SettingsService.Save(Settings);
            RebuildEntries();
            RebuildPreview();
        }

        public void RebuildPreview()
        {
            var blocks = new List<PreviewBlockViewModel>();
            var searching = !string.IsNullOrWhiteSpace(SearchText);
            var vmByModel = new Dictionary<FilterRule, RuleViewModel>();
            foreach (var vm in Entries.OfType<RuleViewModel>())
            {
                vmByModel[vm.Model] = vm;
            }

            foreach (var node in _document.Nodes)
            {
                switch (node)
                {
                    case CommentNode comment when !searching:
                        blocks.Add(new PreviewBlockViewModel(string.Join("\n", comment.Lines), null, true));
                        break;
                    case BlankNode blank when !searching:
                        blocks.Add(new PreviewBlockViewModel(new string('\n', Math.Max(blank.Count, 1)), null, false));
                        break;
                    case RawNode raw when !searching:
                        blocks.Add(new PreviewBlockViewModel(raw.Text, null, false));
                        break;
                    case FilterRule rule:
                    {
                        if (!vmByModel.TryGetValue(rule, out var vm))
                        {
                            continue;
                        }

                        var lines = FilterWriter.WriteRule(rule, false);
                        blocks.Add(new PreviewBlockViewModel(string.Join("\n", lines), vm, false));
                        break;
                    }
                }
            }

            PreviewBlocks.Clear();
            foreach (var block in blocks)
            {
                PreviewBlocks.Add(block);
            }

            PreviewText = FilterWriter.Write(_document, false);
            RaisePropertyChanged(nameof(PreviewText));

            var target = SelectedRule == null ? null : PreviewBlocks.FirstOrDefault(b => ReferenceEquals(b.Rule, SelectedRule));
            SetSelectedBlock(target);
        }

        private void SetSelectedBlock(PreviewBlockViewModel? block)
        {
            if (ReferenceEquals(_selectedBlock, block))
            {
                return;
            }

            if (_selectedBlock != null)
            {
                _selectedBlock.IsSelected = false;
            }

            _selectedBlock = block;
            if (_selectedBlock != null)
            {
                _selectedBlock.IsSelected = true;
            }

            RaisePropertyChanged(nameof(SelectedBlock));
        }

        private void OnRuleChanged(object? sender, EventArgs e)
        {
            _document.IsDirty = true;
            RaisePropertyChanged(nameof(IsDirty), nameof(WindowTitle), nameof(SelectionTitle), nameof(ToggleDisableLabel));
            ScheduleRefresh();
        }

        private void ScheduleRefresh()
        {
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }

        private void Validate()
        {
            Issues.Clear();
            var issues = ValidationService.Validate(_document, Database, Settings.SoundRootDirectory);
            foreach (var issue in issues)
            {
                Issues.Add(issue);
            }

            RefreshFilteredIssues();
            RaisePropertyChanged(nameof(StatusText), nameof(IssueCountText), nameof(IssueCountColor), nameof(IssueSummaryText));
        }

        private void RefreshFilteredIssues()
        {
            IEnumerable<ValidationIssue> query = _issueFilterIndex switch
            {
                1 => Issues,
                2 => Issues.Where(i => i.Severity == IssueSeverity.Error),
                _ => Issues.Where(i => i.Severity != IssueSeverity.Info)
            };

            FilteredIssues.Clear();
            foreach (var issue in query)
            {
                FilteredIssues.Add(issue);
            }

            RaisePropertyChanged(nameof(IssueSummaryText));
        }

        /// <summary>单击问题即定位：若规则被搜索或折叠隐藏则自动展开/清搜索，并切到相关页签。</summary>
        public void SelectIssue(ValidationIssue? issue)
        {
            if (issue?.Rule == null)
            {
                return;
            }

            var vm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, issue.Rule));
            if (vm == null && !string.IsNullOrWhiteSpace(SearchText))
            {
                SearchText = string.Empty;
                vm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, issue.Rule));
            }

            if (vm == null)
            {
                // 可能在折叠分组里：临时展开全部分组定位
                _collapsedSections.Clear();
                Settings.CollapsedSectionLines = new List<int>();
                RebuildEntries();
                RebuildPreview();
                vm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, issue.Rule));
            }

            if (vm != null)
            {
                SelectedIssueTabIndex = ResolveTabIndexForIssue(issue.Message);
                SelectedEntry = vm;
            }
        }

        private int _selectedTabIndex;

        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set => SetProperty(ref _selectedTabIndex, value);
        }

        private int SelectedIssueTabIndex
        {
            set => SelectedTabIndex = value;
        }

        private static int ResolveTabIndexForIssue(string message)
        {
            if (message.Contains("音效") || message.Contains("音量") || message.Contains("提示音"))
            {
                return 2;
            }

            if (message.Contains("颜色") || message.Contains("字体") || message.Contains("光柱") || message.Contains("图标"))
            {
                return 1;
            }

            return 0;
        }

        // ==================== 规则编辑 ====================

        public void AddRule()
        {
            PushUndo(false);

            // 默认以「注释停用草稿」插入，避免无条件 Show 在玩家填完物品前就截胡下方全部掉落
            var rule = new FilterRule { IsShow = true, IsDisabled = true, OriginallyDisabled = false };
            rule.GetOrCreateAction("SetBorderColor").Args.AddRange(new[] { "200", "200", "200", "255" });
            rule.GetOrCreateAction("SetTextColor").Args.AddRange(new[] { "255", "255", "255", "255" });
            rule.GetOrCreateAction("SetFontSize").Args.Add("36");
            rule.MarkModified();

            var insertAt = SelectedRule == null ? _document.Nodes.Count : _document.Nodes.IndexOf(SelectedRule.Model) + 1;
            if (insertAt > 0 && _document.Nodes[insertAt - 1] is not BlankNode)
            {
                _document.Nodes.Insert(insertAt, new BlankNode { Count = 1 });
                insertAt++;
            }

            _document.Nodes.Insert(insertAt, rule);
            _document.Nodes.Insert(insertAt, new CommentNode { Lines = { "# 新建规则草稿" }, LineNumber = rule.LineNumber });
            _document.IsDirty = true;
            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                SearchText = string.Empty;
            }

            RebuildEntries();
            var vm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, rule));
            if (vm != null)
            {
                SelectedEntry = vm;
            }

            RebuildPreview();
            Validate();
            StatusMessage = "已添加规则草稿（默认注释停用，不会截胡掉落）：选好物品后点顶部「显示」启用";
        }

        private void DuplicateRule()
        {
            var source = SelectedRule?.Model;
            if (source == null)
            {
                return;
            }

            PushUndo(false);

            var copy = new FilterRule { IsShow = source.IsShow, IsDisabled = source.IsDisabled, Title = source.Title };
            foreach (var condition in source.Conditions)
            {
                copy.Conditions.Add(condition.Clone());
            }

            foreach (var action in source.Actions)
            {
                copy.Actions.Add(action.Clone());
            }

            copy.ExtraLines.AddRange(source.ExtraLines);
            copy.MarkModified();

            var insertAt = _document.Nodes.IndexOf(source) + 1;
            _document.Nodes.Insert(insertAt, new BlankNode { Count = 1 });
            _document.Nodes.Insert(insertAt + 1, copy);
            _document.IsDirty = true;

            RebuildEntries();
            var vm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, copy));
            if (vm != null)
            {
                SelectedEntry = vm;
            }

            RebuildPreview();
            Validate();
            StatusMessage = "已复制规则";
        }

        private void DeleteRule()
        {
            var rule = SelectedRule?.Model;
            if (rule == null)
            {
                return;
            }

            var ordinal = _document.Rules.ToList().IndexOf(rule);
            PushUndo(false);

            // 只带走这条规则自己的标题行，保留上方的分组注释（例如「# 通货」）
            TakeTitleLine(rule);
            _document.Nodes.Remove(rule);
            _document.IsDirty = true;

            RebuildEntries(Math.Max(0, ordinal - 1));
            RebuildPreview();
            Validate();
            StatusMessage = "已删除规则（可按 Ctrl+Z 撤销）";
        }

        private void MoveRule(int direction)
        {
            var rule = SelectedRule?.Model;
            if (rule == null)
            {
                return;
            }

            var index = _document.Nodes.IndexOf(rule);
            var neighbourRule = direction < 0 ? FindPreviousRule(index) : FindNextRule(index);
            if (neighbourRule == null)
            {
                return;
            }

            PushUndo(false);

            var title = TakeTitleLine(rule);
            var neighbourTitle = TakeTitleLine(neighbourRule);

            var ruleIndex = _document.Nodes.IndexOf(rule);
            var neighbourIndex = _document.Nodes.IndexOf(neighbourRule);
            _document.Nodes[ruleIndex] = neighbourRule;
            _document.Nodes[neighbourIndex] = rule;

            InsertTitleLine(_document.Nodes.IndexOf(rule), title);
            InsertTitleLine(_document.Nodes.IndexOf(neighbourRule), neighbourTitle);

            _document.IsDirty = true;
            RebuildEntries();
            RebuildPreview();
            Validate();
        }

        private void MoveRuleToEdge(bool toTop)
        {
            var rule = SelectedRule?.Model;
            if (rule == null)
            {
                return;
            }

            var target = toTop ? _document.Rules.FirstOrDefault() : _document.Rules.LastOrDefault();
            if (target == null || ReferenceEquals(target, rule))
            {
                return;
            }

            PushUndo(false);
            var title = TakeTitleLine(rule);
            _document.Nodes.Remove(rule);

            int insertAt;
            if (toTop)
            {
                var firstRule = _document.Rules.First();
                insertAt = _document.Nodes.IndexOf(firstRule);
            }
            else
            {
                var lastRule = _document.Rules.Last();
                insertAt = _document.Nodes.IndexOf(lastRule) + 1;
            }

            _document.Nodes.Insert(insertAt, rule);
            InsertTitleLine(insertAt, title);
            _document.IsDirty = true;

            RebuildEntries();
            RebuildPreview();
            Validate();
            StatusMessage = toTop ? "已移到所有规则最前面（最高优先级，注意首条命中机制）" : "已移到所有规则最后面";
        }

        private string? TakeTitleLine(FilterRule rule)
        {
            var nodes = _document.Nodes;
            var index = nodes.IndexOf(rule);
            if (index <= 0 || nodes[index - 1] is not CommentNode comment || comment.Lines.Count == 0)
            {
                return null;
            }

            var line = comment.Lines[^1];
            var text = line.TrimStart('#').Trim();
            if (text.Length == 0 || text.All(ch => ch == '=' || ch == '-' || ch == '*'))
            {
                return null;
            }

            comment.Lines.RemoveAt(comment.Lines.Count - 1);
            if (comment.Lines.Count == 0)
            {
                nodes.RemoveAt(index - 1);
            }

            return line;
        }

        private void InsertTitleLine(int index, string? titleLine)
        {
            if (string.IsNullOrEmpty(titleLine))
            {
                return;
            }

            var comment = new CommentNode();
            comment.Lines.Add(titleLine);
            _document.Nodes.Insert(index, comment);
        }

        private FilterRule? FindPreviousRule(int beforeIndex)
        {
            for (var i = beforeIndex - 1; i >= 0; i--)
            {
                if (_document.Nodes[i] is FilterRule rule)
                {
                    return rule;
                }
            }

            return null;
        }

        private FilterRule? FindNextRule(int afterIndex)
        {
            for (var i = afterIndex + 1; i < _document.Nodes.Count; i++)
            {
                if (_document.Nodes[i] is FilterRule rule)
                {
                    return rule;
                }
            }

            return null;
        }

        // ==================== 物品 ====================

        public void AddItemsToSelected(IEnumerable<ItemEntry> items)
        {
            var rule = SelectedRule;
            if (rule == null)
            {
                return;
            }

            var added = rule.AddItems(items);
            StatusMessage = added > 0
                ? $"已为规则新增 {added} 个物品（已在规则中的自动跳过）"
                : "所选物品已经在规则中，未重复添加";
        }

        public void ReplaceItemsOnSelected(IEnumerable<ItemEntry> items)
        {
            var rule = SelectedRule;
            if (rule == null)
            {
                return;
            }

            var list = items.ToList();
            rule.ReplaceItems(list.Select(i => i.NameEn));
            StatusMessage = list.Count == 0
                ? "已清空物品标签：若该规则无其它过滤条件会变成通配规则，请补充条件或设为「停用」"
                : $"已更新规则物品列表（共 {list.Count} 项）";
        }

        public void AddUniquesToSelected(IEnumerable<UniqueEntry> uniques)
        {
            var rule = SelectedRule;
            if (rule == null)
            {
                return;
            }

            var list = uniques.ToList();
            if (list.Count == 0)
            {
                return;
            }

            rule.AddUniques(list);

            var baseCount = list.Select(u => u.BaseEn).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            StatusMessage = $"已按 {list.Count} 件传奇添加筛选：{baseCount} 个基底（同基底的其它传奇也会命中）";
        }

        public void AddClassesToSelected(IEnumerable<string> classes)
        {
            var rule = SelectedRule;
            if (rule == null)
            {
                return;
            }

            var added = rule.AddClasses(classes);
            StatusMessage = added > 0 ? $"已添加 {added} 个物品类别" : "所选类别已在规则中";
        }

        public void ReplaceClassesOnSelected(IEnumerable<string> classes)
        {
            if (SelectedRule == null)
            {
                return;
            }

            var list = classes.ToList();
            SelectedRule.ReplaceClasses(list);
            StatusMessage = $"已更新物品类别（共 {list.Count} 个）";
        }

        public void RemoveItemFromSelected(string nameEn) => SelectedRule?.RemoveItem(nameEn);

        public void RemoveClassFromSelected(string nameEn) => SelectedRule?.RemoveClass(nameEn);

        private void AddCustomCondition()
        {
            if (SelectedRule == null)
            {
                return;
            }

            if (SelectedRule.TryAddConditionLine(NewConditionLine, out var message))
            {
                NewConditionLine = string.Empty;
                RebuildPreview();
                Validate();
            }

            CustomConditionStatus = message;
            StatusMessage = message;
        }

        // ==================== 批量复制外观 ====================

        private readonly List<AppearanceTargetItem> _allAppearanceTargets = new();
        private string _appearanceTargetFilter = string.Empty;
        private string _appearanceCopyStatus = string.Empty;

        public ObservableCollection<AppearanceTargetItem> FilteredAppearanceTargets { get; } = new();

        public string AppearanceTargetFilter
        {
            get => _appearanceTargetFilter;
            set
            {
                if (SetProperty(ref _appearanceTargetFilter, value))
                {
                    RefreshFilteredAppearanceTargets();
                }
            }
        }

        public string AppearanceCopyStatus
        {
            get => _appearanceCopyStatus;
            set => SetProperty(ref _appearanceCopyStatus, value);
        }

        public void RefreshAppearanceTargets()
        {
            var previouslyChecked = _allAppearanceTargets.Where(t => t.IsChecked).Select(t => t.Rule.Model).ToHashSet();
            _allAppearanceTargets.Clear();
            var sourceModel = SelectedRule?.Model;
            foreach (var ruleVm in Entries.OfType<RuleViewModel>())
            {
                if (ReferenceEquals(ruleVm.Model, sourceModel))
                {
                    continue;
                }

                _allAppearanceTargets.Add(new AppearanceTargetItem(ruleVm) { IsChecked = previouslyChecked.Contains(ruleVm.Model) });
            }

            RefreshFilteredAppearanceTargets();
            AppearanceCopyStatus = string.Empty;
        }

        private void RefreshFilteredAppearanceTargets()
        {
            FilteredAppearanceTargets.Clear();
            var q = AppearanceTargetFilter.Trim();
            foreach (var item in _allAppearanceTargets)
            {
                if (q.Length > 0
                    && !item.Headline.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && !item.Subline.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FilteredAppearanceTargets.Add(item);
            }
        }

        private void SetVisibleAppearanceTargets(bool value)
        {
            foreach (var item in FilteredAppearanceTargets)
            {
                item.IsChecked = value;
            }
        }

        private static readonly string[] CopyableAppearanceActions =
        {
            "SetBorderColor", "SetBackgroundColor", "SetTextColor", "SetFontSize", "PlayEffect", "MinimapIcon"
        };

        private void ApplyAppearanceToTargets()
        {
            var source = SelectedRule?.Model;
            if (source == null)
            {
                return;
            }

            var targets = _allAppearanceTargets.Where(t => t.IsChecked).Select(t => t.Rule.Model).ToList();
            if (targets.Count == 0)
            {
                AppearanceCopyStatus = "请先勾选要应用外观的规则（可用上方搜索筛选）。";
                return;
            }

            PushUndo(false);
            foreach (var target in targets)
            {
                foreach (var keyword in CopyableAppearanceActions)
                {
                    target.RemoveAction(keyword);
                    var sourceAction = source.GetAction(keyword);
                    if (sourceAction != null)
                    {
                        target.Actions.Add(sourceAction.Clone());
                    }
                }

                target.MarkModified();
            }

            _document.IsDirty = true;
            var ordinal = _document.Rules.ToList().IndexOf(source);
            RebuildEntries(ordinal);
            RebuildPreview();
            Validate();
            RefreshAppearanceTargets();
            var msg = $"已将当前颜色/字号/光柱/图标同步到 {targets.Count} 条规则（可用 Ctrl+Z 撤销）";
            AppearanceCopyStatus = msg;
            StatusMessage = msg;
        }

        // ==================== 撤销 / 重做 ====================

        private void PushUndo(bool coalesce = false)
        {
            if (coalesce && _coalesceUndoTimer.IsEnabled && ReferenceEquals(_coalesceRule, SelectedRule?.Model))
            {
                _coalesceUndoTimer.Stop();
                _coalesceUndoTimer.Start();
                return;
            }

            _coalesceUndoTimer.Stop();
            var text = FilterWriter.Write(_document, false);
            if (_undo.Count > 0 && _undo[^1] == text)
            {
                return;
            }

            _undo.Add(text);
            if (_undo.Count > 60)
            {
                _undo.RemoveAt(0);
            }

            _redo.Clear();
            if (coalesce)
            {
                _coalesceRule = SelectedRule?.Model;
                _coalesceUndoTimer.Start();
            }
            else
            {
                _coalesceRule = null;
            }

            RaisePropertyChanged(nameof(CanUndo), nameof(CanRedo));
            RaiseCommandStates();
        }

        private void Undo()
        {
            if (_undo.Count == 0)
            {
                return;
            }

            _coalesceUndoTimer.Stop();
            _coalesceRule = null;
            _redo.Add(FilterWriter.Write(_document, false));
            var text = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            ApplyText(text);
            StatusMessage = "已撤销";
        }

        private void Redo()
        {
            if (_redo.Count == 0)
            {
                return;
            }

            _coalesceUndoTimer.Stop();
            _coalesceRule = null;
            _undo.Add(FilterWriter.Write(_document, false));
            var text = _redo[^1];
            _redo.RemoveAt(_redo.Count - 1);
            ApplyText(text);
            StatusMessage = "已重做";
        }

        private void ApplyText(string text)
        {
            // 重解析前先记录当前选中规则序号，重解析后按序号恢复（而非引用比较失败回第一条）
            var selectedOrdinal = SelectedRule != null ? _document.Rules.ToList().IndexOf(SelectedRule.Model) : -1;
            var document = FilterParser.Parse(text, _document.FilePath);
            document.HasBom = _document.HasBom;
            document.Encoding = _document.Encoding;
            document.NewLine = _document.NewLine;
            document.IsDirty = true;
            _document = document;

            RebuildEntries(selectedOrdinal >= 0 ? selectedOrdinal : null);
            RebuildPreview();
            Validate();
            RaisePropertyChanged(nameof(CanUndo), nameof(CanRedo), nameof(IsDirty), nameof(WindowTitle));
            RaiseCommandStates();
        }

        private void CopyPreview()
        {
            try
            {
                Clipboard.SetText(PreviewText);
                StatusMessage = "完整过滤器文本已复制到剪贴板";
            }
            catch (Exception ex)
            {
                StatusMessage = $"复制失败：{ex.Message}";
            }
        }

        private void RaiseCommandStates()
        {
            foreach (var command in new[]
                     {
                         DuplicateRuleCommand, DeleteRuleCommand, MoveUpCommand, MoveDownCommand,
                         MoveToTopCommand, MoveToBottomCommand, ToggleDisableCommand, ToggleShowCommand,
                         UndoCommand, RedoCommand, ReloadCommand, OpenFilterFolderCommand,
                         AddCustomConditionCommand, ApplyAppearanceCommand
                     })
            {
                (command as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>「批量同步外观」列表中的一行。</summary>
    public sealed class AppearanceTargetItem : ObservableObject
    {
        private bool _isChecked;

        public AppearanceTargetItem(RuleViewModel rule)
        {
            Rule = rule;
        }

        public RuleViewModel Rule { get; }

        public string Headline => Rule.Headline;

        public string Subline => Rule.Subline;

        public bool IsChecked
        {
            get => _isChecked;
            set => SetProperty(ref _isChecked, value);
        }
    }
}
