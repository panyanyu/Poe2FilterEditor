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

        private bool _appearanceTargetsInitialized;

        // ==================== 标题注释 ====================

        private CommentNode? FindAdjacentTitleComment(FilterRule rule)
        {
            var index = _document.Nodes.IndexOf(rule);
            if (index <= 0 || _document.Nodes[index - 1] is not CommentNode comment || comment.Lines.Count != 1)
            {
                return null;
            }

            var raw = comment.Lines[0].TrimStart('#').Trim();
            if (raw.Length == 0 || raw.All(ch => ch is '=' or '-' or '*'))
            {
                return null;
            }

            return comment;
        }

        private string GetRuleTitle(FilterRule rule)
        {
            var comment = FindAdjacentTitleComment(rule);
            return comment == null ? string.Empty : CleanTitleText(comment.Lines[0]);
        }

        private static string CleanTitleText(string text)
        {
            var line = text.Replace("\r", " ").Replace("\n", " ").Trim();
            line = line.TrimStart('#').Trim();
            return line.Length > 200 ? line.Substring(0, 200) : line;
        }

        private void SetRuleTitle(FilterRule rule, string clean)
        {
            var existing = FindAdjacentTitleComment(rule);
            if (clean.Length == 0)
            {
                if (existing != null)
                {
                    _document.Nodes.Remove(existing);
                }

                rule.Title = string.Empty;
                return;
            }

            var formatted = "# " + clean;
            if (existing != null)
            {
                existing.Lines[0] = formatted;
            }
            else
            {
                _document.Nodes.Insert(_document.Nodes.IndexOf(rule), new CommentNode { Lines = { formatted } });
            }

            rule.Title = clean;
        }

        // ==================== 列表 / 预览 ====================

        private void AfterDocumentReplaced()
        {
            _refreshTimer.Stop();
            _coalesceUndoTimer.Stop();
            _undo.Clear();
            _redo.Clear();
            _undoPaths.Clear();
            _redoPaths.Clear();
            _coalesceRule = null;
            _savedText = FilterWriter.Write(_document, false);
            _document.IsDirty = false;
            FilterWriter.UpdateLineNumbers(_document);

            RebuildEntries();
            RebuildPreview();
            Validate();
            if (_appearanceTargetsInitialized)
            {
                RefreshAppearanceTargets();
            }

            RaisePropertyChanged(nameof(WindowTitle), nameof(FilePathText), nameof(FilePathShortText), nameof(FileName),
                nameof(RuleCount), nameof(RuleListHeader), nameof(IsDirty), nameof(StatusText), nameof(EncodingText),
                nameof(NewLineText), nameof(CanUndo), nameof(CanRedo), nameof(ToggleDisableLabel), nameof(RuleTitleText));
            RaiseCommandStates();
        }

        private List<RuleSegment> BuildSegments(out List<SectionEntry> allSections)
        {
            var segments = new List<RuleSegment>();
            allSections = new List<SectionEntry>();
            var current = new RuleSegment();
            segments.Add(current);

            var nodes = _document.Nodes;
            var titleCounts = new Dictionary<string, int>(StringComparer.Ordinal);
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

                        var shortTitle = ShortenSectionTitle(comment);
                        var sameTitleIndex = titleCounts.TryGetValue(shortTitle, out var seen) ? seen : 0;
                        titleCounts[shortTitle] = sameTitleIndex + 1;
                        var key = $"{shortTitle}#{sameTitleIndex}";
                        var legacyCollapsed = _legacyCollapsedLines.Contains(comment.LineNumber);
                        if (legacyCollapsed)
                        {
                            _collapsedSections.Add(key);
                        }

                        var sec = new SectionEntry(ShortenSectionTitle(comment), comment.LineNumber)
                        {
                            SectionKey = key,
                            IsExpanded = !_collapsedSections.Contains(key)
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

            if (_legacyCollapsedLines.Count > 0)
            {
                _legacyCollapsedLines.Clear();
                Settings.CollapsedSectionLines = new List<int>();
                Settings.CollapsedSectionKeys = _collapsedSections.ToList();
                SaveSettings();
            }

            return segments;
        }

        private static string ShortenSectionTitle(CommentNode comment)
        {
            var text = comment.Text;
            return text.Length > 110 ? text.Substring(0, 110) + "…" : text;
        }

        private static string ShortTitleOf(FilterRule rule, string title) =>
            title.Length > 60 ? title.Substring(0, 60) + "…" : title;

        private string ShortTitleOf(FilterRule rule)
        {
            var title = GetRuleTitle(rule);
            return title.Length > 60 ? title.Substring(0, 60) + "…" : title;
        }

        private bool MatchesQuery(FilterRule rule, string title, string sectionTitle, string query)
        {
            if (title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || sectionTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (rule.HeaderComment?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                return true;
            }

            foreach (var condition in rule.Conditions)
            {
                if (condition.Keyword.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || FilterCatalog.ChineseOfCondition(condition.Keyword).Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                foreach (var value in condition.Values)
                {
                    if (value.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || Database.ChineseClassName(value).Contains(query, StringComparison.OrdinalIgnoreCase)
                        || Database.Lookup(value).NameCn.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            foreach (var action in rule.Actions)
            {
                if (action.Keyword.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || FilterCatalog.ChineseOfAction(action.Keyword).Contains(query, StringComparison.OrdinalIgnoreCase)
                    || action.Args.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            return rule.EffectiveExtraStatements().Any(e => e.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        private void RebuildEntries(int? preferredRuleOrdinal = null, FilterRule? preferredModel = null)
        {
            FilterWriter.UpdateLineNumbers(_document);
            var previousModel = SelectedRule?.Model;
            var query = SearchText.Trim();
            var searching = query.Length > 0;

            if (preferredModel == null && preferredRuleOrdinal is >= 0)
            {
                preferredModel = _document.Rules.ElementAtOrDefault(preferredRuleOrdinal.Value);
            }

            Entries.Clear();
            var segments = BuildSegments(out _);

            foreach (var seg in segments)
            {
                // 没有规则的纯装饰注释/文件头注释块不在左栏生成「0 条」空分组（原文仍保留在文档与预览中）。
                if (seg.Rules.Count == 0)
                {
                    continue;
                }

                if (!searching && seg.Section != null)
                {
                    seg.Section.RuleCount = seg.Rules.Count;
                    Entries.Add(seg.Section);
                }

                var sectionTitle = seg.Section?.Title ?? string.Empty;
                foreach (var (rule, rawTitle) in seg.Rules)
                {
                    if (searching && !MatchesQuery(rule, rawTitle, sectionTitle, query))
                    {
                        continue;
                    }

                    if (!searching && seg.Section != null && !seg.Section.IsExpanded)
                    {
                        continue;
                    }

                    var vm = new RuleViewModel(rule, Database, Settings.ShowChineseNames)
                    {
                        Title = ShortTitleOf(rule, rawTitle),
                        SectionTitle = sectionTitle,
                        BeforeEdit = coalesce => PushUndo(coalesce)
                    };
                    vm.SetFilePath(_document.FilePath);
                    vm.SetSoundRoot(Settings.SoundRootDirectory);
                    vm.Changed += OnRuleChanged;
                    Entries.Add(vm);
                }
            }

            // 恢复选中：优先同一模型引用，其次指定的目标规则，再次距离目标全文档序号最近的可见规则。
            var ruleVms = Entries.OfType<RuleViewModel>().ToList();
            var ruleIndexByModel = new Dictionary<FilterRule, int>();
            var idx = 0;
            foreach (var r in _document.Rules)
            {
                ruleIndexByModel[r] = idx++;
            }

            RuleViewModel? restored = previousModel == null
                ? null
                : ruleVms.FirstOrDefault(v => ReferenceEquals(v.Model, previousModel));

            if (restored == null && preferredModel != null)
            {
                restored = ruleVms.FirstOrDefault(v => ReferenceEquals(v.Model, preferredModel));
                if (restored == null && ruleVms.Count > 0 && ruleIndexByModel.TryGetValue(preferredModel, out var targetIndex))
                {
                    restored = ruleVms
                        .OrderBy(v => Math.Abs(ruleIndexByModel[v.Model] - targetIndex))
                        .ThenBy(v => ruleIndexByModel[v.Model])
                        .First();
                }
            }

            restored ??= ruleVms.FirstOrDefault();
            _selectedEntry = restored;

            RaisePropertyChanged(nameof(SelectedEntry), nameof(SelectedRule), nameof(HasSelection),
                nameof(SelectionTitle), nameof(RuleTitleText), nameof(RuleCount), nameof(RuleListHeader), nameof(ToggleDisableLabel));
            RaiseCommandStates();
        }

        /// <summary>点击分组标题折叠 / 展开其下规则。</summary>
        public void ToggleSectionExpanded(SectionEntry? section)
        {
            if (section == null)
            {
                return;
            }

            if (_collapsedSections.Contains(section.SectionKey))
            {
                _collapsedSections.Remove(section.SectionKey);
            }
            else
            {
                _collapsedSections.Add(section.SectionKey);
            }

            Settings.CollapsedSectionKeys = _collapsedSections.ToList();
            SaveSettings();
            RebuildEntries(preferredModel: SelectedRule?.Model);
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

            // 原位更新预览块而不是 Clear/Add 重建全部容器，避免编辑时预览滚动位置跳回顶部/选中行。
            for (var i = 0; i < blocks.Count; i++)
            {
                if (i < PreviewBlocks.Count)
                {
                    var existing = PreviewBlocks[i];
                    var next = blocks[i];
                    existing.UpdateContent(next.Text, next.Rule, next.IsComment);
                }
                else
                {
                    PreviewBlocks.Add(blocks[i]);
                }
            }

            while (PreviewBlocks.Count > blocks.Count)
            {
                PreviewBlocks.RemoveAt(PreviewBlocks.Count - 1);
            }

            PreviewText = FilterWriter.Write(_document, false);
            RaisePropertyChanged(nameof(PreviewText));

            var target = SelectedRule == null ? null : PreviewBlocks.FirstOrDefault(b => ReferenceEquals(b.Rule, SelectedRule));
            SetSelectedBlock(target);
            SyncDirtyState();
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
            SyncDirtyState();
            RaisePropertyChanged(nameof(SelectionTitle), nameof(ToggleDisableLabel));
            ScheduleRefresh();
        }

        private void ScheduleRefresh()
        {
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }

        private void Validate()
        {
            FilterWriter.UpdateLineNumbers(_document);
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

            RaisePropertyChanged(nameof(IssueSummaryText), nameof(HasRenameQuickFixes));
            (RenameAllFixesCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }

        /// <summary>单击问题即定位：若规则被搜索或折叠隐藏则只清除搜索/展开目标所在分组，并切到相关页签。</summary>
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
                // 只展开目标所在分组，保留其它分组的折叠状态。
                var segments = BuildSegments(out _);
                foreach (var seg in segments)
                {
                    if (seg.Section != null && seg.Rules.Any(r => ReferenceEquals(r.Rule, issue.Rule)))
                    {
                        _collapsedSections.Remove(seg.Section.SectionKey);
                    }
                }

                Settings.CollapsedSectionKeys = _collapsedSections.ToList();
                SaveSettings();
                RebuildEntries(preferredModel: issue.Rule);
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

            var rule = new FilterRule { IsShow = true, IsDisabled = true, OriginallyDisabled = false };
            rule.GetOrCreateAction("SetBorderColor").Args.AddRange(new[] { "200", "200", "200", "255" });
            rule.GetOrCreateAction("SetTextColor").Args.AddRange(new[] { "255", "255", "255", "255" });
            rule.GetOrCreateAction("SetFontSize").Args.Add("36");
            rule.MarkModified();

            var insertAt = SelectedRule == null ? _document.Nodes.Count : _document.Nodes.IndexOf(SelectedRule.Model) + 1;
            var nodes = new List<FilterNode>();
            if (insertAt > 0 && insertAt <= _document.Nodes.Count && _document.Nodes[insertAt - 1] is not BlankNode)
            {
                nodes.Add(new BlankNode { Count = 1 });
            }

            nodes.Add(new CommentNode { Lines = { "# 新建规则草稿" } });
            nodes.Add(rule);
            _document.Nodes.InsertRange(insertAt, nodes);
            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();

            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                SearchText = string.Empty;
            }

            RebuildEntries(preferredModel: rule);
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
            CommitPendingEdits?.Invoke();
            var source = SelectedRule?.Model;
            if (source == null)
            {
                return;
            }

            PushUndo(false);
            var copy = source.Clone(modified: true);
            var sourceTitleComment = FindAdjacentTitleComment(source);
            var sourceTitleLine = sourceTitleComment?.Lines[0];

            var insertAt = _document.Nodes.IndexOf(source) + 1;
            var nextIsBlank = insertAt < _document.Nodes.Count && _document.Nodes[insertAt] is BlankNode;
            var block = new List<FilterNode> { new BlankNode { Count = 1 } };
            if (!string.IsNullOrEmpty(sourceTitleLine))
            {
                block.Add(new CommentNode { Lines = { sourceTitleLine } });
            }

            block.Add(copy);
            if (!nextIsBlank)
            {
                block.Add(new BlankNode { Count = 1 });
            }

            _document.Nodes.InsertRange(insertAt, block);
            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();

            RebuildEntries(preferredModel: copy);
            var vm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, copy));
            if (vm != null)
            {
                SelectedEntry = vm;
            }

            RebuildPreview();
            Validate();
            StatusMessage = "已复制规则（含标题注释）";
        }

        private void DeleteRule()
        {
            CommitPendingEdits?.Invoke();
            var targets = GetBatchTargetRules()
                .OrderBy(r => _document.Nodes.IndexOf(r)).ToList();
            if (targets.Count == 0)
            {
                return;
            }

            var targetSet = targets.ToHashSet();
            var allRules = _document.Rules.ToList();
            var firstOrdinal = allRules.IndexOf(targets[0]);
            FilterRule? targetAfterDelete = null;
            for (var i = firstOrdinal - 1; i >= 0; i--)
            {
                if (!targetSet.Contains(allRules[i]))
                {
                    targetAfterDelete = allRules[i];
                    break;
                }
            }

            if (targetAfterDelete == null)
            {
                for (var i = firstOrdinal + 1; i < allRules.Count; i++)
                {
                    if (!targetSet.Contains(allRules[i]))
                    {
                        targetAfterDelete = allRules[i];
                        break;
                    }
                }
            }

            PushUndo(false);
            // 自后往前删，避免移除标题注释或前一条规则后索引漂移。
            foreach (var rule in targets.OrderByDescending(r => _document.Nodes.IndexOf(r)).ToList())
            {
                TakeTitleLine(rule);
                _document.Nodes.Remove(rule);
            }

            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();

            RebuildEntries(preferredModel: targetAfterDelete);
            RebuildPreview();
            Validate();
            StatusMessage = targets.Count == 1
                ? "已删除规则（可按 Ctrl+Z 撤销）"
                : $"已删除 {targets.Count} 条规则（可按 Ctrl+Z 一次撤销）";
            NotifySelectionSetChanged();
        }

        private List<FilterRule> GetBatchTargetRules()
        {
            var fromView = GetMultiSelectedRules?.Invoke()
                .Where(r => r != null && _document.Nodes.Contains(r))
                .Distinct()
                .ToList();
            if (fromView is { Count: > 0 })
            {
                return fromView;
            }

            return SelectedRule != null ? new List<FilterRule> { SelectedRule.Model } : new List<FilterRule>();
        }

        private bool CanMoveSelectedSingle() => SelectedRule != null && GetBatchTargetRules().Count <= 1;

        public bool IsMultiSelectActive => GetBatchTargetRules().Count > 1;

        public string MultiSelectHint => IsMultiSelectActive
            ? $"已选中 {GetBatchTargetRules().Count} 条规则：下方显示/隐藏/启停/删除与右键批量操作作用于全部选中规则"
            : string.Empty;

        public void NotifySelectionSetChanged()
        {
            RaisePropertyChanged(nameof(IsMultiSelectActive), nameof(MultiSelectHint), nameof(ToggleDisableLabel));
            RaiseCommandStates();
        }

        public void BatchSetShow(bool show)
        {
            CommitPendingEdits?.Invoke();
            var targets = GetBatchTargetRules();
            if (targets.Count == 0)
            {
                return;
            }

            PushUndo(false);
            foreach (var rule in targets)
            {
                rule.IsDisabled = false;
                rule.IsShow = show;
                rule.MarkModified();
            }

            RefreshAfterBatchRulesEdit(targets.Count == 1
                ? (show ? "已设为显示（Show）" : "已设为隐藏（Hide）")
                : $"已将 {targets.Count} 条选中规则设为「{(show ? "显示 Show" : "隐藏 Hide")}」（一次 Ctrl+Z 撤销）");
        }

        private void ToggleDisableRules()
        {
            CommitPendingEdits?.Invoke();
            var targets = GetBatchTargetRules();
            if (targets.Count == 0)
            {
                return;
            }

            var targetDisabled = !targets.All(r => r.IsDisabled);
            PushUndo(false);
            foreach (var rule in targets)
            {
                rule.IsDisabled = targetDisabled;
                rule.MarkModified();
            }

            RefreshAfterBatchRulesEdit(targets.Count == 1
                ? (targetDisabled ? "已停用规则" : "已启用规则")
                : $"已批量{(targetDisabled ? "停用" : "启用")} {targets.Count} 条规则（一次 Ctrl+Z 撤销）");
        }

        private void RefreshAfterBatchRulesEdit(string message)
        {
            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();
            RebuildEntries(preferredModel: SelectedRule?.Model);
            RebuildPreview();
            Validate();
            StatusMessage = message;
            NotifySelectionSetChanged();
        }

        private void MoveRule(int direction)
        {
            CommitPendingEdits?.Invoke();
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

            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();
            RebuildEntries(preferredModel: rule);
            RebuildPreview();
            Validate();
        }

        private void MoveRuleToEdge(bool toTop)
        {
            CommitPendingEdits?.Invoke();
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
            InsertTitleLine(_document.Nodes.IndexOf(rule), title);
            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();

            RebuildEntries(preferredModel: rule);
            RebuildPreview();
            Validate();
            StatusMessage = toTop ? "已移到所有规则最前面（最高优先级，注意首条命中机制）" : "已移到所有规则最后面";
        }

        /// <summary>只取紧邻规则的「单行标题注释」；多行分组说明绝不拆行搬走。</summary>
        private string? TakeTitleLine(FilterRule rule)
        {
            var nodes = _document.Nodes;
            var index = nodes.IndexOf(rule);
            if (index <= 0 || nodes[index - 1] is not CommentNode comment || comment.Lines.Count != 1)
            {
                return null;
            }

            var line = comment.Lines[0];
            var text = line.TrimStart('#').Trim();
            if (text.Length == 0 || text.All(ch => ch == '=' || ch == '-' || ch == '*'))
            {
                return null;
            }

            nodes.RemoveAt(index - 1);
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
            CommitPendingEdits?.Invoke();
            var rule = SelectedRule;
            if (rule == null)
            {
                return;
            }

            var list = uniques.Where(u => u != null).ToList();
            if (list.Count == 0)
            {
                return;
            }

            var baseCount = list.Select(u => u.BaseEn)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (baseCount == 0)
            {
                return;
            }

            if (rule.CanAddUniqueToCurrentRule)
            {
                rule.AddUniques(list);
                StatusMessage = $"已按 {list.Count} 件传奇添加筛选：{baseCount} 个基底（同基底的其它传奇也会命中）";
                return;
            }

            // 当前规则已有非纯 Unique 稀有度：复制外观自动新建一条启用的独立传奇规则，原规则保持不动。
            PushUndo(false);
            var model = rule.Model;
            var created = new FilterRule
            {
                IsShow = true,
                IsDisabled = false,
                OriginallyDisabled = false
            };

            foreach (var keyword in CopyableAppearanceActions)
            {
                var sourceAction = model.GetAction(keyword);
                if (sourceAction != null)
                {
                    created.AddAction(sourceAction.Clone());
                }
            }

            var rarity = new FilterCondition("Rarity", CompareOp.Implicit);
            rarity.Values.Add("Unique");
            created.AddCondition(rarity);

            var baseCondition = new FilterCondition("BaseType", CompareOp.Equal);
            baseCondition.Values.AddRange(list.Select(u => u.BaseEn)
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .Distinct(StringComparer.OrdinalIgnoreCase));
            created.AddCondition(baseCondition);
            created.MarkModified();

            var sourceTitle = GetRuleTitle(model);
            var legendTitle = string.IsNullOrWhiteSpace(sourceTitle)
                ? $"传奇基底筛选（{list.Count} 件）"
                : $"{sourceTitle} - 传奇";
            if (legendTitle.Length > 60)
            {
                legendTitle = legendTitle.Substring(0, 60) + "…";
            }

            var block = new List<FilterNode>
            {
                new BlankNode { Count = 1 },
                new CommentNode { Lines = { "# " + legendTitle } },
                created
            };
            var insertAt = _document.Nodes.IndexOf(model) + 1;
            _document.Nodes.InsertRange(insertAt, block);
            FilterWriter.UpdateLineNumbers(_document);
            SyncDirtyState();

            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                SearchText = string.Empty;
            }

            RebuildEntries(preferredModel: created);
            var createdVm = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, created));
            if (createdVm != null)
            {
                SelectedEntry = createdVm;
            }

            RebuildPreview();
            Validate();
            StatusMessage = $"原规则已有非纯传奇稀有度，已复制外观新建独立启用传奇规则（{baseCount} 个基底），原规则未改动；可 Ctrl+Z 撤销";
        }

        // ==================== 按比较符分组的物品 / 类别编辑 ====================

        public void AddItemsToGroup(ConditionChipGroupViewModel group, IEnumerable<ItemEntry> items)
        {
            CommitPendingEdits?.Invoke();
            var added = group.AddValues(items.Where(i => i != null).Select(i => i.NameEn));
            StatusMessage = added > 0
                ? $"已为「{group.GroupTitle}」新增 {added} 个物品"
                : "所选物品已在本组中，未重复添加";
        }

        public void ReplaceItemsInGroup(ConditionChipGroupViewModel group, IEnumerable<ItemEntry> items)
        {
            CommitPendingEdits?.Invoke();
            var list = items.Where(i => i != null).ToList();
            group.SetValues(list.Select(i => i.NameEn));
            StatusMessage = $"已更新「{group.GroupTitle}」的物品列表（共 {list.Count} 项）";
        }

        public void RemoveItemFromGroup(ConditionChipGroupViewModel group, string nameEn)
        {
            CommitPendingEdits?.Invoke();
            group.RemoveValue(nameEn);
        }

        public void RemoveChipGroup(ConditionChipGroupViewModel group)
        {
            CommitPendingEdits?.Invoke();
            if (!group.CanRemove)
            {
                return;
            }

            group.Clear();
            StatusMessage = $"已移除「{group.GroupTitle}」整组条件（Ctrl+Z 可撤销）";
        }

        public void RemoveRarityGroup(RarityGroupViewModel group)
        {
            CommitPendingEdits?.Invoke();
            if (!group.CanRemove)
            {
                return;
            }

            group.Clear();
            StatusMessage = "已移除这组稀有度条件（Ctrl+Z 可撤销）";
        }

        public void AddClassesToGroup(ConditionChipGroupViewModel group, IEnumerable<string> classes)
        {
            CommitPendingEdits?.Invoke();
            var added = group.AddValues(classes);
            StatusMessage = added > 0 ? $"已为「{group.GroupTitle}」添加 {added} 个类别" : "所选类别已在本组中";
        }

        public void ReplaceClassesInGroup(ConditionChipGroupViewModel group, IEnumerable<string> classes)
        {
            CommitPendingEdits?.Invoke();
            var list = classes.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
            group.SetValues(list);
            StatusMessage = $"已更新「{group.GroupTitle}」的类别列表（共 {list.Count} 个）";
        }

        public void RemoveClassFromGroup(ConditionChipGroupViewModel group, string classEn)
        {
            CommitPendingEdits?.Invoke();
            group.RemoveValue(classEn);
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

        public void RemoveExtraLineFromSelected(int index)
        {
            if (SelectedRule == null)
            {
                return;
            }

            SelectedRule.RemoveExtraLine(index);
            RebuildPreview();
            Validate();
            StatusMessage = "已移除选中的原始行（可按 Ctrl+Z 撤销）";
        }

        private void AddCustomCondition()
        {
            if (SelectedRule == null)
            {
                return;
            }

            if (SelectedRule.TryAddLine(NewConditionLine, AllowUnknownConditionLine, out var message))
            {
                NewConditionLine = string.Empty;
                RebuildPreview();
                Validate();
            }

            CustomConditionStatus = message;
            StatusMessage = message;
        }

        // ==================== 改名快速修复 ====================

        public bool HasRenameQuickFixes => Issues.Any(i => i.HasQuickFix);

        public void ApplyQuickFixToIssue(ValidationIssue? issue)
        {
            if (issue?.HasQuickFix != true || issue.Rule == null)
            {
                return;
            }

            CommitPendingEdits?.Invoke();
            PushUndo(false);
            var count = RenameBaseTypeValues(issue.Rule, issue.QuickFixFrom!, issue.QuickFixTo!);
            if (count == 0)
            {
                StatusMessage = "该规则里已经没有对应的旧名称（可能已被修改）。";
                return;
            }

            AfterQuickFixApplied(
                $"已将「{issue.QuickFixFrom}」替换为「{issue.QuickFixTo}」（{count} 处，Ctrl+Z 可撤销）",
                issue.Rule);
        }

        public void ApplyAllRenameQuickFixes()
        {
            CommitPendingEdits?.Invoke();
            var targets = Issues
                .Where(i => i.HasQuickFix && i.Rule != null)
                .GroupBy(i => (Rule: i.Rule!, From: i.QuickFixFrom!.ToLowerInvariant()))
                .Select(g => g.First())
                .ToList();
            if (targets.Count == 0)
            {
                return;
            }

            PushUndo(false);
            var total = 0;
            foreach (var issue in targets)
            {
                total += RenameBaseTypeValues(issue.Rule!, issue.QuickFixFrom!, issue.QuickFixTo!);
            }

            if (total == 0)
            {
                StatusMessage = "当前没有需要替换的旧名称。";
                return;
            }

            AfterQuickFixApplied($"已一键替换全部改名项（共替换 {total} 处旧名值，一次 Ctrl+Z 可全部撤销）", targets[0].Rule);
        }

        private int RenameBaseTypeValues(FilterRule rule, string fromEn, string toEn)
        {
            var replaced = 0;
            foreach (var condition in rule.FindConditions("BaseType").ToList())
            {
                for (var i = 0; i < condition.Values.Count; i++)
                {
                    if (!condition.Values[i].Equals(fromEn, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    replaced++;
                    // 若该行已经含有新名（其它位置），直接移除旧值而不产生重复标签。
                    if (condition.Values.Where((_, idx) => idx != i).Any(v => v.Equals(toEn, StringComparison.OrdinalIgnoreCase)))
                    {
                        condition.Values.RemoveAt(i);
                        i--;
                    }
                    else
                    {
                        condition.Values[i] = toEn;
                    }
                }

                rule.MarkModified();
            }

            return replaced;
        }

        private void AfterQuickFixApplied(string message, FilterRule? preferredRule)
        {
            SyncDirtyState();
            RebuildEntries(preferredModel: preferredRule);
            RebuildPreview();
            Validate();
            StatusMessage = message;
            RaiseCommandStates();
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
            _appearanceTargetsInitialized = true;
            var previouslyChecked = _allAppearanceTargets
                .Where(t => t.IsChecked)
                .Select(t => t.Rule.Model)
                .ToHashSet();
            _allAppearanceTargets.Clear();

            var sourceModel = SelectedRule?.Model;
            var vmByModel = Entries.OfType<RuleViewModel>()
                .GroupBy(v => v.Model)
                .ToDictionary(g => g.Key, g => g.First());

            // 面向全文档规则，不因左栏搜索或分组折叠而漏掉目标规则。
            foreach (var rule in _document.Rules)
            {
                if (ReferenceEquals(rule, sourceModel))
                {
                    continue;
                }

                if (!vmByModel.TryGetValue(rule, out var ruleVm))
                {
                    ruleVm = new RuleViewModel(rule, Database, Settings.ShowChineseNames);
                }

                _allAppearanceTargets.Add(new AppearanceTargetItem(ruleVm) { IsChecked = previouslyChecked.Contains(rule) });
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
                    && !item.Subline.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && !(item.Rule.Model.HeaderComment?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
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
            CommitPendingEdits?.Invoke();
            var source = SelectedRule?.Model;
            if (source == null)
            {
                return;
            }

            var targets = _allAppearanceTargets
                .Where(t => t.IsChecked && !ReferenceEquals(t.Rule.Model, source))
                .Select(t => t.Rule.Model)
                .ToList();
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
                        target.AddAction(sourceAction.Clone());
                    }
                }

                target.MarkModified();
            }

            SyncDirtyState();
            RebuildEntries(preferredModel: source);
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
            _undoPaths.Add(_document.FilePath);
            if (_undo.Count > 60)
            {
                _undo.RemoveAt(0);
                _undoPaths.RemoveAt(0);
            }

            _redo.Clear();
            _redoPaths.Clear();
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
            CommitPendingEdits?.Invoke();
            if (_undo.Count == 0)
            {
                return;
            }

            _coalesceUndoTimer.Stop();
            _coalesceRule = null;
            _redo.Add(FilterWriter.Write(_document, false));
            _redoPaths.Add(_document.FilePath);
            var text = _undo[^1];
            var filePath = _undoPaths.Count == _undo.Count ? _undoPaths[^1] : _document.FilePath;
            _undo.RemoveAt(_undo.Count - 1);
            if (_undoPaths.Count == _undo.Count + 1)
            {
                _undoPaths.RemoveAt(_undoPaths.Count - 1);
            }

            ApplyText(text, filePath);
            StatusMessage = "已撤销";
        }

        private void Redo()
        {
            CommitPendingEdits?.Invoke();
            if (_redo.Count == 0)
            {
                return;
            }

            _coalesceUndoTimer.Stop();
            _coalesceRule = null;
            _undo.Add(FilterWriter.Write(_document, false));
            _undoPaths.Add(_document.FilePath);
            var text = _redo[^1];
            var filePath = _redoPaths.Count == _redo.Count ? _redoPaths[^1] : _document.FilePath;
            _redo.RemoveAt(_redo.Count - 1);
            if (_redoPaths.Count == _redo.Count + 1)
            {
                _redoPaths.RemoveAt(_redoPaths.Count - 1);
            }

            ApplyText(text, filePath);
            StatusMessage = "已重做";
        }

        private void ApplyText(string text, string? filePath)
        {
            var selectedOrdinal = SelectedRule != null ? _document.Rules.ToList().IndexOf(SelectedRule.Model) : -1;
            var document = FilterParser.Parse(text, filePath);
            document.HasBom = _document.HasBom;
            document.Encoding = _document.Encoding;
            document.NewLine = _document.NewLine;
            document.IsDirty = !string.Equals(text, _savedText, StringComparison.Ordinal);
            _document = document;

            _lastSyncedDiskHash = SafeDiskHash(filePath);
            RestartFileWatcher();
            RebuildEntries(selectedOrdinal >= 0 ? selectedOrdinal : null);
            RebuildPreview();
            Validate();
            if (_appearanceTargetsInitialized)
            {
                RefreshAppearanceTargets();
            }

            RaisePropertyChanged(nameof(CanUndo), nameof(CanRedo), nameof(IsDirty), nameof(WindowTitle), nameof(StatusText),
                nameof(FilePathText), nameof(FilePathShortText), nameof(FileName), nameof(OpenFilterFolderCommand));
            RaiseCommandStates();
            (ReloadCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (OpenFilterFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();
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
                         AddCustomConditionCommand, ApplyAppearanceCommand, RenameAllFixesCommand,
                         BatchShowCommand, BatchHideCommand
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
