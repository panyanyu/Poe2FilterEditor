using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    public sealed partial class MainViewModel : ObservableObject
    {
        private readonly List<string> _undo = new();
        private readonly List<string> _redo = new();
        private readonly List<string?> _undoPaths = new();
        private readonly List<string?> _redoPaths = new();
        private readonly DispatcherTimer _refreshTimer;
        private readonly DispatcherTimer _coalesceUndoTimer;
        private readonly DispatcherTimer _settingsCommitTimer;
        private FilterRule? _coalesceRule;
        private readonly HashSet<string> _collapsedSections = new(StringComparer.Ordinal);
        private readonly HashSet<int> _legacyCollapsedLines = new();
        private bool _settingsDirty;
        private string _savedText = string.Empty;
        private readonly bool _persistSettings;

        private FilterDocument _document = new();
        private PaneEntry? _selectedEntry;
        private PreviewBlockViewModel? _selectedBlock;
        private string _searchText = string.Empty;
        private string _statusMessage = "就绪";
        private bool _showIssues;
        private bool _isStartupSample;
        private int _issueFilterIndex;
        private bool _allowUnknownConditionLine;
        private string _mappingStatus = string.Empty;
        private bool _mappingStatusIsError;

        public MainViewModel() : this(null, persistSettings: true)
        {
        }

        /// <summary>
        /// 可用 initialDocumentText 直接注入内存中的过滤器文本。注入内存文本时默认不读写本机真实用户设置/用户映射，
        /// 避免单元测试与预览相互污染。
        /// </summary>
        public MainViewModel(string? initialDocumentText) : this(initialDocumentText, persistSettings: initialDocumentText == null)
        {
        }

        private MainViewModel(string? initialDocumentText, bool persistSettings)
        {
            _persistSettings = persistSettings;
            Settings = persistSettings ? SettingsService.Load() : new AppSettings();
            if (persistSettings)
            {
                foreach (var line in Settings.CollapsedSectionLines ?? new List<int>())
                {
                    _legacyCollapsedLines.Add(line);
                }
            }

            var userMappingPath = persistSettings
                ? (Settings.UserMappingFile ?? SettingsService.DefaultUserMappingFile)
                : Path.Combine(Path.GetTempPath(), "poe2-vm-isolated-" + Guid.NewGuid().ToString("N") + ".user.json");
            Database = ItemDatabase.Load(AppContext.BaseDirectory, userMappingPath);
            BaselineStorageDirectory = persistSettings
                ? SettingsService.BaselinesDirectory
                : Path.Combine(Path.GetTempPath(), "poe2-vm-baselines", Guid.NewGuid().ToString("N"));

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _refreshTimer.Tick += (_, _) =>
            {
                _refreshTimer.Stop();
                RebuildPreview();
                Validate();
            };

            _coalesceUndoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _coalesceUndoTimer.Tick += (_, _) =>
            {
                _coalesceUndoTimer.Stop();
                _coalesceRule = null;
            };

            _settingsCommitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _settingsCommitTimer.Tick += (_, _) =>
            {
                _settingsCommitTimer.Stop();
                FlushSettings();
            };

            NewCommand = new RelayCommand(() => NewDocument(true));
            OpenCommand = new RelayCommand(OpenFile);
            SaveCommand = new RelayCommand(() => Save());
            SaveAsCommand = new RelayCommand(() => SaveAs());
            ExportGameCommand = new RelayCommand(() => ExportToGameFolder());
            OpenFilterFolderCommand = new RelayCommand(OpenContainingFolder, () => !string.IsNullOrEmpty(Document.FilePath));
            AddRuleCommand = new RelayCommand(AddRule);
            DuplicateRuleCommand = new RelayCommand(DuplicateRule, () => SelectedRule != null);
            DeleteRuleCommand = new RelayCommand(DeleteRule, () => SelectedRule != null);
            MoveUpCommand = new RelayCommand(() => MoveRule(-1), CanMoveSelectedSingle);
            MoveDownCommand = new RelayCommand(() => MoveRule(1), CanMoveSelectedSingle);
            MoveToTopCommand = new RelayCommand(() => MoveRuleToEdge(true), CanMoveSelectedSingle);
            MoveToBottomCommand = new RelayCommand(() => MoveRuleToEdge(false), CanMoveSelectedSingle);
            ToggleDisableCommand = new RelayCommand(ToggleDisableRules, () => SelectedRule != null);
            BatchShowCommand = new RelayCommand(() => BatchSetShow(true), () => SelectedRule != null);
            BatchHideCommand = new RelayCommand(() => BatchSetShow(false), () => SelectedRule != null);
            SyncToGameCommand = new RelayCommand(() => SyncToGameFolder(), () => true);
            MergeUpstreamCommand = new RelayCommand(() => ShowMergeDialog?.Invoke());
            ToggleShowCommand = new RelayCommand(() => SelectedRule?.SetShow(!SelectedRule.IsShow), () => SelectedRule != null);
            UndoCommand = new RelayCommand(Undo, () => CanUndo);
            RedoCommand = new RelayCommand(Redo, () => CanRedo);
            CopyPreviewCommand = new RelayCommand(CopyPreview);
            ReloadCommand = new RelayCommand(Reload, () => !string.IsNullOrEmpty(Document.FilePath));
            ShowIssuesCommand = new RelayCommand(() => ShowIssues = !ShowIssues);
            DismissSampleBannerCommand = new RelayCommand(() => IsStartupSample = false);
            AddCustomConditionCommand = new RelayCommand(AddCustomCondition, () => SelectedRule != null);
            SelectAllAppearanceTargetsCommand = new RelayCommand(() => SetVisibleAppearanceTargets(true));
            ClearAppearanceTargetsCommand = new RelayCommand(() => SetVisibleAppearanceTargets(false));
            ApplyAppearanceCommand = new RelayCommand(ApplyAppearanceToTargets, () => SelectedRule != null);
            RenameAllFixesCommand = new RelayCommand(() => ApplyAllRenameQuickFixes(), () => HasRenameQuickFixes);

            if (initialDocumentText != null)
            {
                _document = FilterParser.Parse(initialDocumentText, null);
                _document.EndsWithNewLine = initialDocumentText.EndsWith('\n');
                AfterDocumentReplaced();
            }
            else
            {
                LoadStartupDocument();
            }

            if (Database.LoadWarnings.Count > 0)
            {
                StatusMessage = Database.LoadWarnings[0];
            }
        }

        public ItemDatabase Database { get; }

        public AppSettings Settings { get; }

        public FilterDocument Document => _document;

        /// <summary>由视图注入：在保存/撤销/切换前强制提交 Delay 与 LostFocus 控件的待写回值。</summary>
        public Action? CommitPendingEdits { get; set; }

        /// <summary>由主窗口注入：返回左栏当前多选的规则模型（至少为 SelectedEntry）；未注入时退回当前选中规则。</summary>
        public Func<IReadOnlyList<FilterRule>>? GetMultiSelectedRules { get; set; }

        /// <summary>由主窗口注入：打开“合并新版上游过滤器”窗口。</summary>
        public Action? ShowMergeDialog { get; set; }

        /// <summary>由主窗口注入：外部文件与本地修改同时冲突时的三按钮选择；未注入时回退标准 YesNoCancel 消息框。</summary>
        public Func<string, ExternalSaveDecision>? ExternalSaveDecisionProvider { get; set; }

        /// <summary>测试或自动化可注入的保存路径选择器；为 null 时弹出系统 SaveFileDialog。</summary>
        public Func<string, string?, string?, string?>? PickSavePathOverride { get; set; }

        public enum ExternalSaveDecision
        {
            Cancel,
            Overwrite,
            Reload,
            SaveAs
        }

        public ObservableCollection<PaneEntry> Entries { get; } = new();

        public ObservableCollection<PreviewBlockViewModel> PreviewBlocks { get; } = new();

        public ObservableCollection<ValidationIssue> Issues { get; } = new();

        public ObservableCollection<ValidationIssue> FilteredIssues { get; } = new();

        public ICommand NewCommand { get; }
        public ICommand OpenCommand { get; }
        public ICommand SaveCommand { get; }
        public ICommand SaveAsCommand { get; }
        public ICommand ExportGameCommand { get; }
        public ICommand OpenFilterFolderCommand { get; }
        public ICommand AddRuleCommand { get; }
        public ICommand DuplicateRuleCommand { get; }
        public ICommand DeleteRuleCommand { get; }
        public ICommand MoveUpCommand { get; }
        public ICommand MoveDownCommand { get; }
        public ICommand MoveToTopCommand { get; }
        public ICommand MoveToBottomCommand { get; }
        public ICommand ToggleDisableCommand { get; }
        public ICommand ToggleShowCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand RedoCommand { get; }
        public ICommand CopyPreviewCommand { get; }
        public ICommand ReloadCommand { get; }
        public ICommand ShowIssuesCommand { get; }
        public ICommand DismissSampleBannerCommand { get; }
        public ICommand AddCustomConditionCommand { get; }
        public ICommand SelectAllAppearanceTargetsCommand { get; }
        public ICommand ClearAppearanceTargetsCommand { get; }
        public ICommand ApplyAppearanceCommand { get; }
        public ICommand RenameAllFixesCommand { get; }
        public ICommand BatchShowCommand { get; }
        public ICommand BatchHideCommand { get; }
        public ICommand SyncToGameCommand { get; }
        public ICommand MergeUpstreamCommand { get; }

        private void SaveSettings()
        {
            if (_persistSettings)
            {
                SettingsService.Save(Settings);
            }
        }

        /// <summary>供窗口几何/折叠等直接持久化调用：测试或非持久化 VM 绝不触碰真实 settings.json。</summary>
        public void SaveWindowSettingsNow() => SaveSettings();

        public void FlushWindowSettings()
        {
            FlushSettings();
            SaveSettings();
        }

        public void FlushSettings()
        {
            _settingsCommitTimer.Stop();
            if (!_settingsDirty)
            {
                return;
            }

            _settingsDirty = false;
            SaveSettings();
            Validate();
        }

        public void StopTimers(bool flushSettings)
        {
            if (flushSettings)
            {
                FlushSettings();
            }

            _refreshTimer.Stop();
            _coalesceUndoTimer.Stop();
            _settingsCommitTimer.Stop();
            StopFileWatcher();

            if (!_persistSettings)
            {
                try
                {
                    if (!string.IsNullOrEmpty(BaselineStorageDirectory) && Directory.Exists(BaselineStorageDirectory))
                    {
                        Directory.Delete(BaselineStorageDirectory, recursive: true);
                    }
                }
                catch
                {
                    // 测试隔离目录清理失败不影响主流程
                }
            }
        }

        /// <summary>执行文档级动作（保存/撤销/打开/关闭）前调用，提交界面里仍在延迟计时或等待失焦的输入。</summary>
        public void PrepareForDocumentAction()
        {
            CommitPendingEdits?.Invoke();
            SyncDirtyState();
            FilterWriter.UpdateLineNumbers(_document);
        }

        // ==================== 状态 ====================

        public string WindowTitle
        {
            get
            {
                var dot = _document.IsDirty ? " •" : string.Empty;
                return $"{_document.FileName}{dot} — POE2 国服过滤器编辑器";
            }
        }

        public string FilePathText => _document.DisplayPath;

        public string FilePathShortText
        {
            get
            {
                if (string.IsNullOrEmpty(_document.FilePath))
                {
                    return "尚未保存到文件";
                }

                var dir = Path.GetFileName(Path.GetDirectoryName(_document.FilePath)?.TrimEnd('\\', '/') ?? string.Empty);
                return string.IsNullOrEmpty(dir) ? _document.FileName : $"{dir}\\{_document.FileName}";
            }
        }

        public string FileName => _document.FileName;

        public int RuleCount => _document.RuleCount;

        public string RuleListHeader => string.IsNullOrWhiteSpace(SearchText)
            ? $"共 {RuleCount} 条"
            : $"筛选出 {Entries.OfType<RuleViewModel>().Count()} / {RuleCount} 条";

        public string ToggleDisableLabel => SelectedRule?.IsDisabled == true ? "启用" : "停用";

        public string StatusText =>
            $"{_document.RuleCount} 条规则 · {EncodingText} · {NewLineText}";

        public string EncodingText => _document.Encoding.CodePage switch
        {
            65001 => _document.HasBom ? "UTF-8 BOM" : "UTF-8",
            936 => "GBK (ANSI)",
            1200 => "UTF-16 LE",
            1201 => "UTF-16 BE",
            12000 => "UTF-32 LE",
            12001 => "UTF-32 BE",
            _ => _document.Encoding.EncodingName
        };

        public string NewLineText => _document.NewLine switch
        {
            "\r\n" => "CRLF",
            "\r" => "CR",
            _ => "LF"
        };

        public string IssueCountText
        {
            get
            {
                var errors = Issues.Count(i => i.Severity == IssueSeverity.Error);
                var warnings = Issues.Count(i => i.Severity == IssueSeverity.Warning);
                var infos = Issues.Count - errors - warnings;
                if (Issues.Count == 0)
                {
                    return "无问题";
                }

                if (errors == 0 && warnings == 0)
                {
                    return $"{infos} 条提示（不碍运行）";
                }

                var parts = new List<string>();
                if (errors > 0)
                {
                    parts.Add($"{errors} 错误");
                }

                if (warnings > 0)
                {
                    parts.Add($"{warnings} 警告");
                }

                return string.Join(" · ", parts);
            }
        }

        public string IssueCountColor
        {
            get
            {
                if (Issues.Any(i => i.Severity == IssueSeverity.Error))
                {
                    return "#E0645A";
                }

                if (Issues.Any(i => i.Severity == IssueSeverity.Warning))
                {
                    return "#E29A4A";
                }

                return Issues.Count > 0 ? "#7FA9C9" : "#6B6156";
            }
        }

        public IReadOnlyList<string> IssueFilterOptions { get; } = new[] { "错误与警告", "全部（含提示）", "仅错误" };

        public int IssueFilterIndex
        {
            get => _issueFilterIndex;
            set
            {
                if (SetProperty(ref _issueFilterIndex, value))
                {
                    RefreshFilteredIssues();
                }
            }
        }

        public string IssueSummaryText => $"显示 {FilteredIssues.Count} / 共 {Issues.Count} 条 · 单击定位";

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public bool ShowIssues
        {
            get => _showIssues;
            set
            {
                if (SetProperty(ref _showIssues, value))
                {
                    if (value && !Issues.Any(i => i.Severity != IssueSeverity.Info) && _issueFilterIndex != 1)
                    {
                        IssueFilterIndex = 1;
                    }
                }
            }
        }

        public bool IsStartupSample
        {
            get => _isStartupSample;
            set => SetProperty(ref _isStartupSample, value);
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value ?? string.Empty))
                {
                    RebuildEntries();
                    RebuildPreview();
                    RaisePropertyChanged(nameof(RuleListHeader));
                    StatusMessage = string.IsNullOrWhiteSpace(_searchText)
                        ? "已清除搜索"
                        : $"正在筛选：{_searchText}（{Entries.OfType<RuleViewModel>().Count()} 条匹配）";
                }
            }
        }

        public bool ShowChineseNames
        {
            get => Settings.ShowChineseNames;
            set
            {
                if (Settings.ShowChineseNames == value)
                {
                    return;
                }

                Settings.ShowChineseNames = value;
                SaveSettings();
                foreach (var vm in Entries.OfType<RuleViewModel>())
                {
                    vm.SetShowChinese(value);
                }

                RaisePropertyChanged(nameof(ShowChineseNames));
            }
        }

        public string SoundRootDirectory
        {
            get => Settings.SoundRootDirectory ?? string.Empty;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (Settings.SoundRootDirectory == normalized)
                {
                    return;
                }

                Settings.SoundRootDirectory = normalized;
                _settingsDirty = true;
                foreach (var vm in Entries.OfType<RuleViewModel>())
                {
                    vm.SetSoundRoot(normalized);
                }

                RaisePropertyChanged(nameof(SoundRootDirectory));
                // 防抖写盘与音效存在性扫描，避免边打字边刷盘/查磁盘。
                _settingsCommitTimer.Stop();
                _settingsCommitTimer.Start();
            }
        }

        public string GameFilterDirectory
        {
            get => Settings.GameFilterDirectory ?? string.Empty;
            set
            {
                var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (Settings.GameFilterDirectory == normalized)
                {
                    return;
                }

                Settings.GameFilterDirectory = normalized;
                SaveSettings();
                RaisePropertyChanged(nameof(GameFilterDirectory));
            }
        }

        private string _newConditionLine = string.Empty;

        public string NewConditionLine
        {
            get => _newConditionLine;
            set => SetProperty(ref _newConditionLine, value);
        }

        public bool AllowUnknownConditionLine
        {
            get => _allowUnknownConditionLine;
            set => SetProperty(ref _allowUnknownConditionLine, value);
        }

        private string _customConditionStatus = string.Empty;

        public string CustomConditionStatus
        {
            get => _customConditionStatus;
            set => SetProperty(ref _customConditionStatus, value);
        }

        public string MappingSummary =>
            $"内置基底 {Database.ItemCount} 条 · 传奇 {Database.UniqueCount} 件 · 类别 {Database.Classes.Count} 个 · 数据版本 {Database.Version ?? "未知"}\n{Database.Source}";

        public string MappingStatus
        {
            get => _mappingStatus;
            private set => SetProperty(ref _mappingStatus, value);
        }

        public bool MappingStatusIsError
        {
            get => _mappingStatusIsError;
            private set => SetProperty(ref _mappingStatusIsError, value);
        }

        /// <summary>事务导入外部映射 JSON（含自定义类别与传奇），成功写用户覆盖文件后才更新内存。</summary>
        public void ImportMapping(string path)
        {
            try
            {
                var count = Database.ImportUserMappingFile(path);
                MappingStatus = $"已导入 {count} 条物品映射（含类别/传奇合并），保存在 {Database.UserFilePath}";
                MappingStatusIsError = false;
                RebuildEntries();
                RebuildPreview();
                Validate();
            }
            catch (Exception ex)
            {
                MappingStatus = $"导入失败：{ex.Message}";
                MappingStatusIsError = true;
            }

            RaisePropertyChanged(nameof(MappingSummary));
        }

        public PaneEntry? SelectedEntry
        {
            get => _selectedEntry;
            set
            {
                if (value is SectionEntry)
                {
                    return;
                }

                if (ReferenceEquals(_selectedEntry, value))
                {
                    return;
                }

                CommitPendingEdits?.Invoke();
                // 提交挂起搜索词可能触发 RebuildEntries 重建了列表项，重定位到当前 Entries 中的同一模型实例。
                if (value is RuleViewModel clickedVm && !Entries.Contains(clickedVm))
                {
                    value = Entries.OfType<RuleViewModel>().FirstOrDefault(v => ReferenceEquals(v.Model, clickedVm.Model));
                }

                if (!SetProperty(ref _selectedEntry, value))
                {
                    return;
                }

                RaisePropertyChanged(nameof(SelectedRule), nameof(HasSelection), nameof(SelectionTitle),
                    nameof(ToggleDisableLabel), nameof(RuleTitleText));
                RaiseCommandStates();

                if (value is RuleViewModel rule)
                {
                    var block = PreviewBlocks.FirstOrDefault(b => ReferenceEquals(b.Rule, rule));
                    if (block != null)
                    {
                        SetSelectedBlock(block);
                    }
                }

                if (_appearanceTargetsInitialized)
                {
                    RefreshAppearanceTargets();
                }
            }
        }

        public RuleViewModel? SelectedRule => _selectedEntry as RuleViewModel;

        public bool HasSelection => SelectedRule != null;

        public string SelectionTitle => SelectedRule == null ? "未选择规则" : SelectedRule.Headline;

        /// <summary>当前规则的单行标题注释（可直接编辑，保存为紧邻规则的 # 注释行）。</summary>
        public string RuleTitleText
        {
            get => SelectedRule == null ? string.Empty : GetRuleTitle(SelectedRule.Model);
            set
            {
                if (SelectedRule == null)
                {
                    return;
                }

                var model = SelectedRule.Model;
                var clean = CleanTitleText(value ?? string.Empty);
                if (GetRuleTitle(model) == clean)
                {
                    return;
                }

                PushUndo(coalesce: true);
                SetRuleTitle(model, clean);
                SelectedRule.UpdateTitle(clean);
                FilterWriter.UpdateLineNumbers(_document);
                SyncDirtyState();
                ScheduleRefresh();
            }
        }

        public PreviewBlockViewModel? SelectedBlock
        {
            get => _selectedBlock;
            set
            {
                if (!SetProperty(ref _selectedBlock, value))
                {
                    return;
                }

                if (value?.Rule != null && !ReferenceEquals(value.Rule, SelectedRule))
                {
                    SelectedEntry = value.Rule;
                }
            }
        }

        public string PreviewText { get; private set; } = string.Empty;

        public bool CanUndo => _undo.Count > 0;

        public bool CanRedo => _redo.Count > 0;

        public bool IsDirty => _document.IsDirty;

        private void SyncDirtyState()
        {
            var dirty = !string.Equals(FilterWriter.Write(_document, false), _savedText, StringComparison.Ordinal);
            _document.IsDirty = dirty;
            RaisePropertyChanged(nameof(IsDirty), nameof(WindowTitle));
        }

        // ==================== 文件 ====================

        private void LoadStartupDocument()
        {
            var last = Settings.LastFilePath;
            if (!string.IsNullOrWhiteSpace(last) && File.Exists(last))
            {
                OpenPath(last!, false);
                return;
            }

            var sample = Path.Combine(AppContext.BaseDirectory, "Samples", "xx-1.0.filter");
            if (!File.Exists(sample))
            {
                sample = Path.Combine(AppContext.BaseDirectory, "xx-1.0.filter");
            }

            if (File.Exists(sample))
            {
                OpenPath(sample, false);
                IsStartupSample = true;
                StatusMessage = "当前载入的是示例过滤器（仅供体验），请用「另存为」保存成自己的过滤器。";
                return;
            }

            NewDocument(false);
        }

        public void OpenFileFromPath(string path, bool remember = true)
        {
            PrepareForDocumentAction();
            OpenPath(path, remember);
        }

        private void OpenPath(string path, bool remember)
        {
            try
            {
                var loaded = FilterFileService.Load(path);
                _document = loaded;
                IsStartupSample = false;
                if (remember)
                {
                    Settings.LastFilePath = path;
                    Settings.LastDirectory = Path.GetDirectoryName(path);
                    SaveSettings();
                }

                StatusMessage = $"已打开 {Path.GetFileName(path)}";
                AfterDocumentReplaced();
                OnDocumentOpenedForWorkflow(path);
            }
            catch (Exception ex)
            {
                Poe2FilterEditor.Services.UserPromptService.Show($"打开文件失败：{ex.Message}", "打开失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenFile()
        {
            PrepareForDocumentAction();
            if (!ConfirmDiscardChanges())
            {
                return;
            }

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "打开过滤器",
                Filter = "过滤器文件 (*.filter)|*.filter|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };

            if (!string.IsNullOrWhiteSpace(Settings.LastDirectory) && Directory.Exists(Settings.LastDirectory))
            {
                dialog.InitialDirectory = Settings.LastDirectory;
            }

            if (dialog.ShowDialog() == true)
            {
                OpenPath(dialog.FileName, true);
            }
        }

        private void NewDocument(bool confirm)
        {
            PrepareForDocumentAction();
            if (confirm && !ConfirmDiscardChanges())
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            var text = $"# POE2 国服物品过滤器\r\n# 创建于 {stamp}\r\n# 提示：规则中的物品名称在界面显示为国服中文名，文件内保存英文内部名。\r\n\r\n";
            _document = FilterParser.Parse(text, null);
            _document.EndsWithNewLine = true;
            IsStartupSample = false;
            _undo.Clear();
            _redo.Clear();
            AfterDocumentReplaced();
            OnNewDocumentForWorkflow();
            StatusMessage = "已新建空过滤器：点击左侧「＋ 新增规则」添加草稿（默认停用，不会截胡掉落）";
        }

        public bool Save()
        {
            PrepareForDocumentAction();
            if (string.IsNullOrEmpty(_document.FilePath))
            {
                return SaveAs();
            }

            return SaveTo(_document.FilePath!, showDialogs: true);
        }

        /// <summary>不弹 SaveFileDialog 直接保存到指定路径（供测试与自动化调用）。</summary>
        public bool SaveToPath(string path) => SaveTo(path, showDialogs: false);

        private string GetDefaultSaveDirectory()
        {
            if (!string.IsNullOrWhiteSpace(Settings.LastDirectory) && Directory.Exists(Settings.LastDirectory))
            {
                return Settings.LastDirectory!;
            }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        }

        public bool SaveAs()
        {
            PrepareForDocumentAction();
            var initialDir = GetDefaultSaveDirectory();
            var suggestedName = _document.FilePath != null ? Path.GetFileName(_document.FilePath) : "my.filter";
            string? chosenPath;

            if (PickSavePathOverride != null)
            {
                chosenPath = PickSavePathOverride("另存为过滤器", initialDir, suggestedName);
                if (string.IsNullOrWhiteSpace(chosenPath))
                {
                    return false;
                }

                if (!chosenPath.EndsWith(".filter", StringComparison.OrdinalIgnoreCase))
                {
                    chosenPath += ".filter";
                }
            }
            else
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "另存为过滤器",
                    Filter = "过滤器文件 (*.filter)|*.filter|所有文件 (*.*)|*.*",
                    FileName = suggestedName,
                    InitialDirectory = initialDir,
                    AddExtension = true,
                    DefaultExt = ".filter"
                };

                if (dialog.ShowDialog() != true)
                {
                    return false;
                }

                chosenPath = dialog.FileName;
            }

            return SaveTo(chosenPath, showDialogs: true);
        }

        public bool ExportToGameFolder()
        {
            PrepareForDocumentAction();
            var dir = ResolveGameFilterDirectory();
            string? chosenPath;

            try
            {
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            catch
            {
                // 目录不可写时交由对话框默认位置
            }

            if (PickSavePathOverride != null)
            {
                chosenPath = PickSavePathOverride("导出过滤器到游戏目录", dir, _document.FileName);
                if (string.IsNullOrWhiteSpace(chosenPath))
                {
                    return false;
                }

                if (!chosenPath.EndsWith(".filter", StringComparison.OrdinalIgnoreCase))
                {
                    chosenPath += ".filter";
                }
            }
            else
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "导出过滤器到游戏目录",
                    Filter = "过滤器文件 (*.filter)|*.filter",
                    FileName = _document.FileName,
                    AddExtension = true,
                    DefaultExt = ".filter"
                };
                if (System.IO.Directory.Exists(dir))
                {
                    dialog.InitialDirectory = dir;
                }

                if (dialog.ShowDialog() != true)
                {
                    return false;
                }

                chosenPath = dialog.FileName;
            }

            if (!SaveTo(chosenPath, showDialogs: true))
            {
                return false;
            }

            var soundResult = SoundService.SyncSoundsToDirectory(
                _document.Rules, chosenPath, Settings.SoundRootDirectory,
                Path.GetDirectoryName(chosenPath) ?? dir);
            GameFilterDirectory = Path.GetDirectoryName(chosenPath) ?? string.Empty;
            Settings.GameExportTargetPath = chosenPath;
            SaveSettings();

            var soundSummary = soundResult.ToSummaryText();
            Poe2FilterEditor.Services.UserPromptService.Show(
                $"已导出到：\n{chosenPath}\n\n" +
                (string.IsNullOrEmpty(soundSummary) ? string.Empty : $"相对音效同步：{soundSummary}\n\n") +
                "接下来在 POE2 游戏内生效：\n" +
                "1. 按 Esc → 选项（Options）→ 界面（UI）\n" +
                "2. 拉到底部「物品过滤器」下拉框，选中刚保存的文件名\n" +
                "   （若已选中该文件但样式没变化，先切到别的过滤器再切回来即可强制重载）\n\n" +
                "以后在本工具里直接 Ctrl+S 会更新这个游戏目录中的文件。",
                "导出成功 — 游戏内刷新步骤",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            StatusMessage = string.IsNullOrEmpty(soundSummary)
                ? "已导出到游戏目录，按提示在游戏「界面 → 物品过滤器」中选中/重选即可生效"
                : $"已导出到游戏目录；{soundSummary}";
            return true;
        }

        public string ResolveGameFilterDirectory()
        {
            if (!string.IsNullOrWhiteSpace(Settings.GameFilterDirectory) && Directory.Exists(Settings.GameFilterDirectory))
            {
                return Settings.GameFilterDirectory!;
            }

            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var candidates = new[]
            {
                Path.Combine(docs, "My Games", "Path of Exile 2"),
                Path.Combine(docs, "Path of Exile 2")
            };
            return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
        }

        private void OpenContainingFolder()
        {
            try
            {
                var path = _document.FilePath;
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var args = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{Path.GetDirectoryName(path)}\"";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = args,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"无法打开文件夹：{ex.Message}";
            }
        }

        private bool SaveTo(string path, bool showDialogs)
        {
            PrepareForDocumentAction();
            FlushSettings();

            var conflictResult = HandleExternalConflictBeforeSave(path, showDialogs);
            if (conflictResult.HasValue)
            {
                return conflictResult.Value;
            }

            if (showDialogs && Entries.OfType<RuleViewModel>().Any(v => v.HasInvalidEditorInput))
            {
                var confirmInvalid = Poe2FilterEditor.Services.UserPromptService.Show(
                    "有输入框中的非法内容尚未生效（例如字号不是 1~45、数值或音量不是合法整数），这些内容不会写进文件。\n\n确定只保存已生效的修改吗？",
                    "存在未生效的非法输入", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (confirmInvalid != MessageBoxResult.Yes)
                {
                    return false;
                }
            }

            var encodingConverted = false;
            try
            {
                string? warning;
                try
                {
                    warning = FilterFileService.Save(_document, path, false);
                }
                catch (EncoderFallbackException)
                {
                    if (!showDialogs)
                    {
                        throw;
                    }

                    var convert = Poe2FilterEditor.Services.UserPromptService.Show(
                        $"当前文件编码（{EncodingText}）无法表示部分新输入的字符（如 emoji 或生僻字）。\n\n是否改用 UTF-8 保存到目标文件？",
                        "编码不兼容", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (convert != MessageBoxResult.Yes)
                    {
                        return false;
                    }

                    _document.Encoding = new UTF8Encoding(false);
                    _document.HasBom = false;
                    encodingConverted = true;
                    warning = FilterFileService.Save(_document, path, false);
                }

                IsStartupSample = false;
                // 保存打断连续打字合并：保存前后的输入不应合并成一个跨过保存点的撤销单元。
                _coalesceUndoTimer.Stop();
                _coalesceRule = null;
                _savedText = FilterWriter.Write(_document, false);
                _document.IsDirty = false;
                FilterWriter.UpdateLineNumbers(_document);

                Settings.LastFilePath = path;
                Settings.LastDirectory = Path.GetDirectoryName(path);
                SaveSettings();

                foreach (var vm in Entries.OfType<RuleViewModel>())
                {
                    vm.SetFilePath(path);
                    vm.RefreshText();
                }

                RebuildPreview();
                Validate();
                RaiseCommandStates();
                RaisePropertyChanged(nameof(IsDirty), nameof(WindowTitle), nameof(FilePathText), nameof(FilePathShortText),
                    nameof(FileName), nameof(StatusText), nameof(EncodingText));

                if (warning != null)
                {
                    StatusMessage = warning;
                    if (showDialogs)
                    {
                        UserPromptService.Show(warning, "已保存（备份警告）", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                else
                {
                    StatusMessage = encodingConverted ? $"已转为 UTF-8 并保存到 {path}" : $"已保存到 {path}";
                }

                OnDocumentSavedForWorkflow(path);
                return true;
            }
            catch (Exception ex)
            {
                if (!showDialogs)
                {
                    StatusMessage = $"保存失败：{ex.Message}";
                    return false;
                }

                Poe2FilterEditor.Services.UserPromptService.Show($"保存失败：{ex.Message}", "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void Reload()
        {
            PrepareForDocumentAction();
            if (string.IsNullOrEmpty(_document.FilePath))
            {
                return;
            }

            if (!ConfirmDiscardChanges())
            {
                return;
            }

            var path = _document.FilePath!;
            OpenPath(path, false);
            StatusMessage = "已重新载入";
        }

        /// <summary>关闭前确认；返回 false 表示取消操作。</summary>
        public bool ConfirmDiscardChanges()
        {
            PrepareForDocumentAction();
            if (!_document.IsDirty)
            {
                return true;
            }

            var result = Poe2FilterEditor.Services.UserPromptService.Show($"「{_document.FileName}」有未保存的修改，是否保存？", "POE2 过滤器编辑器",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            return result switch
            {
                MessageBoxResult.Yes => Save(),
                MessageBoxResult.No => true,
                _ => false
            };
        }
    }
}
