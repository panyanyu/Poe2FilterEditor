using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>
    /// 外部文件监听/冲突保护、工作副本一键同步游戏目录、基线三方合并编排。
    /// 与 MainViewModel.cs / MainViewModel.Document.cs 共用 partial 字段。
    /// </summary>
    public sealed partial class MainViewModel
    {
        private FileSystemWatcher? _fileWatcher;
        private DispatcherTimer? _externalCheckTimer;
        private Dispatcher? _uiDispatcher;
        private string? _lastSyncedDiskHash;
        private string? _lastIgnoredExternalHash;
        private string? _sessionBaselineText;
        private string? _baselineTextForNextSave;
        private bool _externalPromptInProgress;
        private bool _notifiedFileMissing;

        public string BaselineStorageDirectory { get; set; } = string.Empty;

        // ==================== 基线快照 ====================

        public string? GetCurrentBaselineText()
        {
            if (!string.IsNullOrEmpty(_sessionBaselineText))
            {
                return _sessionBaselineText;
            }

            return string.IsNullOrEmpty(_document.FilePath)
                ? null
                : FilterBaselineService.LoadBaselineText(_document.FilePath!, BaselineStorageDirectory);
        }

        /// <summary>供预览/测试直接设置当前会话基线文本。</summary>
        public void SetSessionBaselineText(string text) => _sessionBaselineText = text;

        private void OnDocumentOpenedForWorkflow(string path)
        {
            try
            {
                FilterBaselineService.EnsureBaselineSnapshot(path, BaselineStorageDirectory);
                _sessionBaselineText = FilterBaselineService.LoadBaselineText(path, BaselineStorageDirectory);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"记录基线快照失败：{ex.Message}");
            }

            _baselineTextForNextSave = null;
            _lastSyncedDiskHash = SafeDiskHash(path);
            _lastIgnoredExternalHash = null;
            _notifiedFileMissing = false;
            RestartFileWatcher();
        }

        private void OnDocumentSavedForWorkflow(string path)
        {
            _lastSyncedDiskHash = SafeDiskHash(path);
            _lastIgnoredExternalHash = null;
            _notifiedFileMissing = false;

            try
            {
                var existing = FilterBaselineService.LoadBaselineText(path, BaselineStorageDirectory);
                if (_baselineTextForNextSave != null)
                {
                    FilterBaselineService.SaveBaselineText(path, _baselineTextForNextSave, BaselineStorageDirectory);
                    _sessionBaselineText = _baselineTextForNextSave;
                    _baselineTextForNextSave = null;
                }
                else if (existing == null)
                {
                    // 首次另存为新路径时继承原上游基线，后续上游换版仍可对该工作文件做三方合并。
                    var inherited = _sessionBaselineText ?? FilterWriter.Write(_document, false);
                    FilterBaselineService.SaveBaselineText(path, inherited, BaselineStorageDirectory);
                    _sessionBaselineText = inherited;
                }
                else
                {
                    _sessionBaselineText = existing;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"保存基线快照失败：{ex.Message}");
            }

            RestartFileWatcher();
        }

        private void OnNewDocumentForWorkflow()
        {
            _sessionBaselineText = null;
            _baselineTextForNextSave = null;
            _lastSyncedDiskHash = null;
            _lastIgnoredExternalHash = null;
            StopFileWatcher();
        }

        private static string? SafeDiskHash(string? path)
        {
            try
            {
                return !string.IsNullOrEmpty(path) && File.Exists(path) ? FilterFileService.ComputeSha256Hex(path) : null;
            }
            catch
            {
                return null;
            }
        }

        // ==================== 外部文件监听与冲突保护 ====================

        private void RestartFileWatcher()
        {
            _uiDispatcher ??= Dispatcher.CurrentDispatcher;
            _externalCheckTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background,
                (_, _) => CheckExternalFileChangeNow(), _uiDispatcher);

            _fileWatcher?.Dispose();
            _fileWatcher = null;
            _externalCheckTimer.Stop();

            var path = _document.FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                var full = Path.GetFullPath(path);
                var dir = Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    return;
                }

                var watcher = new FileSystemWatcher(dir, Path.GetFileName(full))
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true,
                    IncludeSubdirectories = false
                };
                FileSystemEventHandler onChange = (_, _) => QueueExternalCheck();
                watcher.Changed += onChange;
                watcher.Created += onChange;
                watcher.Deleted += (_, _) => QueueExternalCheck();
                watcher.Renamed += (_, _) => QueueExternalCheck();
                _fileWatcher = watcher;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"监听文件失败：{ex.Message}");
            }
        }

        private void QueueExternalCheck()
        {
            var dispatcher = _uiDispatcher;
            if (dispatcher == null)
            {
                return;
            }

            dispatcher.BeginInvoke(new Action(() =>
            {
                if (_externalCheckTimer == null)
                {
                    return;
                }

                _externalCheckTimer.Stop();
                _externalCheckTimer.Start();
            }));
        }

        public void StopFileWatcher()
        {
            _fileWatcher?.Dispose();
            _fileWatcher = null;
            _externalCheckTimer?.Stop();
        }

        /// <summary>立即检查磁盘文件哈希是否偏离上次同步状态（定时器与单元测试都可直接调用，结果同步生效）。</summary>
        public void CheckExternalFileChangeNow()
        {
            var path = _document.FilePath;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            if (!File.Exists(path))
            {
                if (!_notifiedFileMissing)
                {
                    _notifiedFileMissing = true;
                    StatusMessage = "磁盘上的过滤器文件已被外部删除或移走（保存时会重新创建）";
                }

                return;
            }

            var diskHash = SafeDiskHash(path);
            if (diskHash == null || string.Equals(diskHash, _lastSyncedDiskHash, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_externalPromptInProgress || string.Equals(diskHash, _lastIgnoredExternalHash, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            PrepareForDocumentAction();
            if (!_document.IsDirty)
            {
                // 本地干净：自动重载，压入撤销快照后可 Ctrl+Z 找回重载前状态。
                if (ReloadFromDiskPreservingUndo())
                {
                    StatusMessage = "检测到外部更新：已自动重新载入磁盘版本（可按 Ctrl+Z 撤销重载）";
                }

                return;
            }

            _externalPromptInProgress = true;
            try
            {
                var result = UserPromptService.Show(
                    "磁盘上的过滤器文件已被外部修改，而本地也有未保存的修改。\n\n" +
                    "是否用磁盘版本覆盖当前编辑内容？\n" +
                    "• 「是」：载入磁盘版本（本地改动会压入撤销栈，可按 Ctrl+Z 找回）\n" +
                    "• 「否」：保留本地未保存修改（稍后用磁盘覆盖前仍会在保存时提醒确认）",
                    "文件被外部修改",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    if (ReloadFromDiskPreservingUndo())
                    {
                        StatusMessage = "已载入磁盘最新版本（本地旧内容可按 Ctrl+Z 找回）";
                    }
                }
                else
                {
                    _lastIgnoredExternalHash = diskHash;
                    StatusMessage = "已保留本地未保存修改；磁盘文件有外部改动，Ctrl+S 保存前会要求确认";
                }
            }
            finally
            {
                _externalPromptInProgress = false;
            }
        }

        /// <summary>从磁盘重新载入当前文件但保留撤销栈（调用前应先压入需要的撤销快照）。</summary>
        public bool ReloadFromDiskPreservingUndo()
        {
            PrepareForDocumentAction();
            var path = _document.FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            PushUndo(false);
            try
            {
                var loaded = FilterFileService.Load(path);
                var undoBackup = new List<string>(_undo);
                var undoPathsBackup = new List<string?>(_undoPaths);
                _document = loaded;
                AfterDocumentReplaced();
                _undo.Clear();
                _undo.AddRange(undoBackup);
                _undoPaths.Clear();
                _undoPaths.AddRange(undoPathsBackup);
                _redo.Clear();
                _redoPaths.Clear();

                _lastSyncedDiskHash = SafeDiskHash(path!);
                _lastIgnoredExternalHash = null;
                _notifiedFileMissing = false;
                RestartFileWatcher();
                RaisePropertyChanged(nameof(CanUndo), nameof(CanRedo), nameof(IsDirty), nameof(WindowTitle));
                return true;
            }
            catch (Exception ex)
            {
                StatusMessage = $"外部重载失败：{ex.Message}";
                return false;
            }
        }

        /// <summary>返回 null 表示继续执行保存；返回非 null 表示已在冲突分支完成处理，调用方直接返回该结果。</summary>
        private bool? HandleExternalConflictBeforeSave(string path, bool showDialogs)
        {
            if (!showDialogs || string.IsNullOrEmpty(_document.FilePath) || !File.Exists(path))
            {
                return null;
            }

            var currentFull = Path.GetFullPath(_document.FilePath);
            var targetFull = Path.GetFullPath(path);
            if (!string.Equals(currentFull, targetFull, StringComparison.OrdinalIgnoreCase))
            {
                // 另存到别的文件时用户已在对话框里确认过目标路径，不在此重复拦截。
                return null;
            }

            var diskHash = SafeDiskHash(path);
            if (diskHash == null || _lastSyncedDiskHash == null
                || string.Equals(diskHash, _lastSyncedDiskHash, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var message =
                "保存前检测到：磁盘上的文件已被外部程序修改，与当前编辑器上次同步的版本不一致。\n\n" +
                "继续直接保存会覆盖外部改动。请选择处理方式：";

            var decision = ExternalSaveDecisionProvider != null
                ? ExternalSaveDecisionProvider(message)
                : FallbackConflictPrompt(message);

            switch (decision)
            {
                case ExternalSaveDecision.Overwrite:
                    return null;
                case ExternalSaveDecision.Reload:
                    var reloadOk = ReloadFromDiskPreservingUndo();
                    StatusMessage = reloadOk
                        ? "已改为重新载入磁盘最新版本（本地旧改动可按 Ctrl+Z 找回）"
                        : StatusMessage;
                    return reloadOk;
                case ExternalSaveDecision.SaveAs:
                    return SaveAs();
                default:
                    StatusMessage = "已取消保存（磁盘外部改动未被覆盖）";
                    return false;
            }
        }

        private static ExternalSaveDecision FallbackConflictPrompt(string message)
        {
            var result = UserPromptService.Show(
                message + "\n\n是(Y) = 覆盖外部文件；否(N) = 重新载入磁盘版本；取消(C) = 暂不保存（如需另存请用「另存为」）",
                "外部文件冲突",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            return result switch
            {
                MessageBoxResult.Yes => ExternalSaveDecision.Overwrite,
                MessageBoxResult.No => ExternalSaveDecision.Reload,
                _ => ExternalSaveDecision.Cancel
            };
        }

        // ==================== 工作副本一键同步游戏目录 ====================

        public bool SyncToGameFolder()
        {
            PrepareForDocumentAction();
            string target;
            var configuredTarget = Settings.GameExportTargetPath;
            if (string.IsNullOrWhiteSpace(configuredTarget))
            {
                var picked = PromptGameTargetPath();
                if (string.IsNullOrWhiteSpace(picked))
                {
                    StatusMessage = "已取消同步到游戏目录";
                    return false;
                }

                target = picked;
                Settings.GameExportTargetPath = target;
                SaveSettings();
            }
            else
            {
                target = configuredTarget;
            }

            var targetDir = Path.GetDirectoryName(target) ?? ResolveGameFilterDirectory();
            GameFilterDirectory = targetDir;

            // 若目标就是当前工作文件路径本身，一键同步等价于正常保存 + 音效同步。
            if (!string.IsNullOrEmpty(_document.FilePath)
                && string.Equals(Path.GetFullPath(target), Path.GetFullPath(_document.FilePath), StringComparison.OrdinalIgnoreCase))
            {
                if (!Save())
                {
                    return false;
                }

                var soundSame = SoundService.SyncSoundsToDirectory(
                    _document.Rules, _document.FilePath, Settings.SoundRootDirectory, targetDir);
                StatusMessage = $"已保存到游戏目录并同步音效：{soundSame.ToSummaryText()}";
                return true;
            }

            try
            {
                if (!WriteWorkingCopyToTarget(target))
                {
                    return false;
                }

                var soundResult = SoundService.SyncSoundsToDirectory(
                    _document.Rules, _document.FilePath, Settings.SoundRootDirectory, targetDir);
                var soundSummary = soundResult.ToSummaryText();

                UserPromptService.Show(
                    $"已把当前工作副本同步到游戏目录：\n{target}\n\n" +
                    (string.IsNullOrEmpty(soundSummary) ? string.Empty : $"音效同步：{soundSummary}\n\n") +
                    $"当前工作文件未改变，仍是：\n{_document.FilePath ?? "（尚未保存到工作文件）"}\n" +
                    "以后编辑后直接点「一键同步到游戏」即可再次覆盖这个游戏目标，不用再选路径。\n\n" +
                    "游戏内刷新：Esc → 选项 → 界面 → 物品过滤器（已选中同名文件时先切走再切回可强制重载）。",
                    "同步到游戏成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                StatusMessage = string.IsNullOrEmpty(soundSummary)
                    ? $"已同步到游戏目录（工作文件不变）：{Path.GetFileName(target)}"
                    : $"已同步到游戏目录（工作文件不变）；{soundSummary}";
                return true;
            }
            catch (Exception ex)
            {
                UserPromptService.Show($"同步到游戏目录失败：{ex.Message}", "同步失败", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusMessage = $"同步到游戏目录失败：{ex.Message}";
                return false;
            }
        }

        private string? PromptGameTargetPath()
        {
            var dir = ResolveGameFilterDirectory();
            try { Directory.CreateDirectory(dir); } catch { }

            if (PickSavePathOverride != null)
            {
                var chosen = PickSavePathOverride("选择要同步到游戏目录的过滤器文件", dir, _document.FileName);
                if (string.IsNullOrWhiteSpace(chosen))
                {
                    return null;
                }

                return chosen.EndsWith(".filter", StringComparison.OrdinalIgnoreCase) ? chosen : chosen + ".filter";
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "选择要同步到游戏目录的过滤器文件（记住此目标，以后一键同步）",
                Filter = "过滤器文件 (*.filter)|*.filter",
                FileName = _document.FileName,
                AddExtension = true,
                DefaultExt = ".filter"
            };
            if (Directory.Exists(dir))
            {
                dialog.InitialDirectory = dir;
            }

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        private bool WriteWorkingCopyToTarget(string target)
        {
            // 通过独立克隆文档写出，绝不修改当前工作文档的 FilePath / IsDirty / OriginalLines。
            var text = FilterWriter.Write(_document, false);
                var targetDoc = FilterParser.Parse(text, target);
                targetDoc.Encoding = _document.Encoding;
                targetDoc.HasBom = _document.HasBom;
                targetDoc.NewLine = _document.NewLine;

            try
            {
                FilterFileService.Save(targetDoc, target, false);
                return true;
            }
            catch (EncoderFallbackException)
            {
                var convert = UserPromptService.Show(
                    "游戏目标文件当前编码无法表示部分新字符（如 emoji），是否将游戏副本转存为 UTF-8（不影响工作文件编码）？",
                    "编码不兼容", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (convert != MessageBoxResult.Yes)
                {
                    return false;
                }

                targetDoc.Encoding = new UTF8Encoding(false);
                targetDoc.HasBom = false;
                FilterFileService.Save(targetDoc, target, false);
                return true;
            }
        }

        // ==================== 上游新版三方合并编排 ====================

        public FilterMergePlan? PrepareMergePlanFromFile(string upstreamFilePath, out string? error, out bool usedFallbackBaseline)
        {
            usedFallbackBaseline = false;
            error = null;
            try
            {
                PrepareForDocumentAction();
                var baselineText = GetCurrentBaselineText();
                if (baselineText == null)
                {
                    // 极端情况（例如从未走 OpenPath 或快照丢失）：退化为以当前文本作基线并明确告知调用方。
                    baselineText = FilterWriter.Write(_document, false);
                    usedFallbackBaseline = true;
                }

                var baselineDoc = FilterParser.Parse(baselineText, null);
                var upstreamDoc = FilterFileService.Load(upstreamFilePath);
                return FilterBaselineService.ComputeMergePlan(baselineDoc, _document, upstreamDoc);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        public FilterDocument? ApplyMergePlan(FilterMergePlan plan)
        {
            CommitPendingEdits?.Invoke();
            PrepareForDocumentAction();
            var previousSavedText = _savedText;

            PushUndo(false);
            var undoBackup = new List<string>(_undo);
            var undoPathsBackup = new List<string?>(_undoPaths);
            var merged = FilterBaselineService.BuildMergedDocument(plan);

            _document = merged;
            AfterDocumentReplaced();

            _undo.Clear();
            _undo.AddRange(undoBackup);
            _undoPaths.Clear();
            _undoPaths.AddRange(undoPathsBackup);

            _savedText = previousSavedText;
            SyncDirtyState();
            _redo.Clear();
            _redoPaths.Clear();

            _sessionBaselineText = plan.UpstreamBaselineText;
            _baselineTextForNextSave = plan.UpstreamBaselineText;
            _lastSyncedDiskHash = null;
            StopFileWatcher();

            StatusMessage =
                $"合并完成：已载入为未保存的新工作文档（共 {merged.RuleCount} 条规则）。请另存为/保存到工作文件位置，不会覆盖上游原文件；按一次 Ctrl+Z 可撤销本次合并。";
            return _document;
        }
    }
}
