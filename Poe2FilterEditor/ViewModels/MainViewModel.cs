using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
        private readonly DispatcherTimer _refreshTimer;
        private readonly DispatcherTimer _coalesceUndoTimer;
        private FilterRule? _coalesceRule;
        private readonly HashSet<int> _collapsedSections = new();

        private FilterDocument _document = new();
        private PaneEntry? _selectedEntry;
        private PreviewBlockViewModel? _selectedBlock;
        private string _searchText = string.Empty;
        private string _statusMessage = "就绪";
        private bool _showIssues;
        private bool _isStartupSample;
        private int _issueFilterIndex = 0;

        public MainViewModel() : this(null)
        {
        }

        /// <summary>可用 initialDocumentText 直接注入内存中的过滤器文本（避免启动读盘，便于测试或预览调用）。</summary>
        public MainViewModel(string? initialDocumentText)
        {
            Settings = SettingsService.Load();
            foreach (var line in Settings.CollapsedSectionLines)
            {
                _collapsedSections.Add(line);
            }

            Database = ItemDatabase.Load(AppContext.BaseDirectory,
                Settings.UserMappingFile ?? SettingsService.DefaultUserMappingFile);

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

            NewCommand = new RelayCommand(() => NewDocument(true));
            OpenCommand = new RelayCommand(OpenFile);
            SaveCommand = new RelayCommand(() => Save());
            SaveAsCommand = new RelayCommand(() => SaveAs());
            ExportGameCommand = new RelayCommand(() => ExportToGameFolder());
            OpenFilterFolderCommand = new RelayCommand(OpenContainingFolder, () => !string.IsNullOrEmpty(Document.FilePath));
            AddRuleCommand = new RelayCommand(AddRule);
            DuplicateRuleCommand = new RelayCommand(DuplicateRule, () => SelectedRule != null);
            DeleteRuleCommand = new RelayCommand(DeleteRule, () => SelectedRule != null);
            MoveUpCommand = new RelayCommand(() => MoveRule(-1), () => SelectedRule != null);
            MoveDownCommand = new RelayCommand(() => MoveRule(1), () => SelectedRule != null);
            MoveToTopCommand = new RelayCommand(() => MoveRuleToEdge(true), () => SelectedRule != null);
            MoveToBottomCommand = new RelayCommand(() => MoveRuleToEdge(false), () => SelectedRule != null);
            ToggleDisableCommand = new RelayCommand(() => SelectedRule?.SetDisabled(!SelectedRule.IsDisabled), () => SelectedRule != null);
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
        }

        public ItemDatabase Database { get; }

        public AppSettings Settings { get; }

        public FilterDocument Document => _document;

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

        /// <summary>状态栏短路径（避免超长绝对路径把操作反馈挤没），完整路径放 ToolTip。</summary>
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

        public string EncodingText => _document.HasBom ? "UTF-8 BOM" : "UTF-8";

        public string NewLineText => _document.NewLine == "\r\n" ? "CRLF" : "LF";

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
                SettingsService.Save(Settings);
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
                SettingsService.Save(Settings);
                foreach (var vm in Entries.OfType<RuleViewModel>())
                {
                    vm.SetSoundRoot(normalized);
                }

                RaisePropertyChanged(nameof(SoundRootDirectory));
                Validate();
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
                SettingsService.Save(Settings);
                RaisePropertyChanged(nameof(GameFilterDirectory));
            }
        }

        private string _newConditionLine = string.Empty;

        public string NewConditionLine
        {
            get => _newConditionLine;
            set => SetProperty(ref _newConditionLine, value);
        }

        private string _customConditionStatus = string.Empty;

        public string CustomConditionStatus
        {
            get => _customConditionStatus;
            set => SetProperty(ref _customConditionStatus, value);
        }

        public string MappingSummary =>
            $"内置基底 {Database.ItemCount} 条 · 传奇 {Database.UniqueCount} 件 · 类别 {Database.Classes.Count} 个 · 数据版本 {Database.Version ?? "未知"}\n{Database.Source}";

        public string MappingStatus { get; private set; } = string.Empty;

        /// <summary>导入外部映射 JSON，合并后写入用户覆盖文件。</summary>
        public void ImportMapping(string path)
        {
            try
            {
                var count = Database.MergeFromFile(path, true);
                Database.SaveUserEntries();
                RebuildEntries();
                RebuildPreview();
                Validate();
                MappingStatus = $"已导入 {count} 条映射，保存在 {Database.UserFilePath}";
            }
            catch (Exception ex)
            {
                MappingStatus = $"导入失败：{ex.Message}";
            }

            RaisePropertyChanged(nameof(MappingSummary), nameof(MappingStatus));
        }

        public PaneEntry? SelectedEntry
        {
            get => _selectedEntry;
            set
            {
                if (value is SectionEntry)
                {
                    // 分组标题不抢占规则选择，避免中栏变成空白
                    return;
                }

                if (!SetProperty(ref _selectedEntry, value))
                {
                    return;
                }

                RaisePropertyChanged(nameof(SelectedRule), nameof(HasSelection), nameof(SelectionTitle),
                    nameof(ToggleDisableLabel));
                RaiseCommandStates();

                if (value is RuleViewModel rule)
                {
                    var block = PreviewBlocks.FirstOrDefault(b => ReferenceEquals(b.Rule, rule));
                    if (block != null)
                    {
                        SetSelectedBlock(block);
                    }
                }
            }
        }

        public RuleViewModel? SelectedRule => _selectedEntry as RuleViewModel;

        public bool HasSelection => SelectedRule != null;

        public string SelectionTitle => SelectedRule == null ? "未选择规则" : SelectedRule.Headline;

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

        // ==================== 文件 ====================

        private void LoadStartupDocument()
        {
            var last = Settings.LastFilePath;
            if (!string.IsNullOrWhiteSpace(last) && File.Exists(last))
            {
                OpenPath(last!, false);
                return;
            }

            var sample = Path.Combine(AppContext.BaseDirectory, "xx-1.0.filter");
            if (File.Exists(sample))
            {
                OpenPath(sample, false);
                IsStartupSample = true;
                StatusMessage = "当前载入的是示例过滤器（仅供体验），请用「另存为」保存成自己的过滤器。";
                return;
            }

            NewDocument(false);
        }

        private void OpenPath(string path, bool remember)
        {
            try
            {
                _document = FilterFileService.Load(path);
                IsStartupSample = false;
                if (remember)
                {
                    Settings.LastFilePath = path;
                    Settings.LastDirectory = Path.GetDirectoryName(path);
                    SettingsService.Save(Settings);
                }

                StatusMessage = $"已打开 {Path.GetFileName(path)}";
                AfterDocumentReplaced();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"打开文件失败：{ex.Message}", "打开失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenFile()
        {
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
            StatusMessage = "已新建空过滤器：点击左侧「＋ 新增规则」添加草稿（默认停用，不会截胡掉落）";
        }

        public bool Save()
        {
            if (string.IsNullOrEmpty(_document.FilePath))
            {
                return SaveAs();
            }

            return SaveTo(_document.FilePath!);
        }

        public bool SaveAs()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "另存为过滤器",
                Filter = "过滤器文件 (*.filter)|*.filter|所有文件 (*.*)|*.*",
                FileName = _document.FilePath != null ? Path.GetFileName(_document.FilePath) : "my.filter",
                AddExtension = true,
                DefaultExt = ".filter"
            };

            if (!string.IsNullOrWhiteSpace(Settings.LastDirectory) && Directory.Exists(Settings.LastDirectory))
            {
                dialog.InitialDirectory = Settings.LastDirectory;
            }

            if (dialog.ShowDialog() != true)
            {
                return false;
            }

            return SaveTo(dialog.FileName);
        }

        /// <summary>导出到游戏过滤器目录，并在保存后给出游戏内刷新步骤。</summary>
        public bool ExportToGameFolder()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出过滤器到游戏目录",
                Filter = "过滤器文件 (*.filter)|*.filter",
                FileName = _document.FileName,
                AddExtension = true,
                DefaultExt = ".filter"
            };

            var dir = ResolveGameFilterDirectory();
            try
            {
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                    if (Directory.Exists(dir))
                    {
                        dialog.InitialDirectory = dir;
                    }
                }
            }
            catch
            {
                // 目录不可写时交由对话框默认位置
            }

            if (dialog.ShowDialog() != true)
            {
                return false;
            }

            if (!SaveTo(dialog.FileName))
            {
                return false;
            }

            GameFilterDirectory = Path.GetDirectoryName(dialog.FileName) ?? string.Empty;
            MessageBox.Show(
                $"已导出到：\n{dialog.FileName}\n\n" +
                "接下来在 POE2 游戏内生效：\n" +
                "1. 按 Esc → 选项（Options）→ 界面（UI）\n" +
                "2. 拉到底部「物品过滤器」下拉框，选中刚保存的文件名\n" +
                "   （若已选中该文件但样式没变化，先切到别的过滤器再切回来即可强制重载）\n\n" +
                "以后在本工具里直接 Ctrl+S 会更新这个游戏目录中的文件。",
                "导出成功 — 游戏内刷新步骤",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            StatusMessage = "已导出到游戏目录，按提示在游戏「界面 → 物品过滤器」中选中/重选即可生效";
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

        private bool SaveTo(string path)
        {
            try
            {
                FilterFileService.Save(_document, path, false);
                IsStartupSample = false;

                Settings.LastFilePath = path;
                Settings.LastDirectory = Path.GetDirectoryName(path);
                SettingsService.Save(Settings);

                foreach (var vm in Entries.OfType<RuleViewModel>())
                {
                    vm.SetFilePath(path);
                    vm.RefreshText();
                }

                RebuildPreview();
                Validate();
                RaiseCommandStates();
                RaisePropertyChanged(nameof(IsDirty), nameof(WindowTitle), nameof(FilePathText), nameof(FilePathShortText),
                    nameof(FileName), nameof(StatusText));
                StatusMessage = $"已保存到 {path}";
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"保存失败：{ex.Message}", "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void Reload()
        {
            if (string.IsNullOrEmpty(_document.FilePath))
            {
                return;
            }

            if (!ConfirmDiscardChanges())
            {
                return;
            }

            OpenPath(_document.FilePath!, false);
            StatusMessage = "已重新载入";
        }

        public bool IsDirty => _document.IsDirty;

        /// <summary>关闭前确认；返回 false 表示取消操作。</summary>
        public bool ConfirmDiscardChanges()
        {
            if (!_document.IsDirty)
            {
                return true;
            }

            var result = MessageBox.Show($"「{_document.FileName}」有未保存的修改，是否保存？", "POE2 过滤器编辑器",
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
