using System;
using System.IO;
using System.Linq;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 音效路径解析与检查。过滤器里的路径是相对客户端目录的，因此可能无法在本地校验。
    /// </summary>
    public static class SoundService
    {
        public static readonly string[] SupportedExtensions = { ".mp3", ".wav", ".ogg" };

        public static string SuggestPath(string chineseName) =>
            $"sounds/{chineseName}{SupportedExtensions[0]}";

        /// <summary>返回解析到的本地绝对路径（可能不存在）。</summary>
        public static string? Resolve(string? soundPath, string? filterPath, string? soundRoot)
        {
            if (string.IsNullOrWhiteSpace(soundPath))
            {
                return null;
            }

            var normalized = soundPath.Replace('\\', '/').Trim();
            var candidates = new System.Collections.Generic.List<string>();

            if (Path.IsPathRooted(normalized))
            {
                candidates.Add(normalized);
            }

            if (!string.IsNullOrWhiteSpace(soundRoot))
            {
                candidates.Add(Path.Combine(soundRoot!, normalized));
            }

            if (!string.IsNullOrWhiteSpace(filterPath))
            {
                var filterDirectory = Path.GetDirectoryName(filterPath);
                if (!string.IsNullOrEmpty(filterDirectory))
                {
                    candidates.Add(Path.Combine(filterDirectory, normalized));
                    candidates.Add(Path.Combine(filterDirectory, "sounds", Path.GetFileName(normalized)));
                }
            }

            candidates.Add(Path.Combine(AppContext.BaseDirectory, normalized));

            return candidates.FirstOrDefault(File.Exists) ?? candidates.FirstOrDefault();
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool Exists, DateTime CheckedUtc)> ExistsCache =
            new(System.StringComparer.OrdinalIgnoreCase);

        public static bool Exists(string? soundPath, string? filterPath, string? soundRoot)
        {
            if (string.IsNullOrWhiteSpace(soundPath))
            {
                return false;
            }

            var key = $"{soundPath}|{filterPath}|{soundRoot}";
            var now = DateTime.UtcNow;
            if (ExistsCache.TryGetValue(key, out var cached) && (now - cached.CheckedUtc).TotalSeconds < 5)
            {
                return cached.Exists;
            }

            var resolved = Resolve(soundPath, filterPath, soundRoot);
            var exists = resolved != null && File.Exists(resolved);
            ExistsCache[key] = (exists, now);
            if (ExistsCache.Count > 4096)
            {
                ExistsCache.Clear();
            }

            return exists;
        }

        /// <summary>CustomAlertSound 支持英文分号分隔多个文件随机播放，按分号拆分并去掉两端空白。</summary>
        public static string[] SplitPaths(string? soundPath) =>
            string.IsNullOrWhiteSpace(soundPath)
                ? Array.Empty<string>()
                : soundPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>返回分号列表中所有在本地找不到的文件路径（单文件时与 Exists 语义一致）。</summary>
        public static System.Collections.Generic.List<string> FindMissingPaths(string? soundPath, string? filterPath, string? soundRoot)
        {
            var missing = new System.Collections.Generic.List<string>();
            foreach (var path in SplitPaths(soundPath))
            {
                if (!Exists(path, filterPath, soundRoot))
                {
                    missing.Add(path);
                }
            }

            return missing;
        }

        public static void ClearExistsCache() => ExistsCache.Clear();

        public static bool HasKnownExtension(string? soundPath)
        {
            if (string.IsNullOrWhiteSpace(soundPath))
            {
                return false;
            }

            var extension = Path.GetExtension(soundPath).ToLowerInvariant();
            return SupportedExtensions.Contains(extension);
        }

        public static string? PickFile(string? initialDirectory)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择音效文件",
                Filter = "音效文件|*.mp3;*.wav;*.ogg|所有文件|*.*",
                CheckFileExists = true
            };

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                dialog.InitialDirectory = initialDirectory;
            }

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        /// <summary>
        /// 把规则引用的非绝对相对音效文件复制到目标目录对应相对路径（缺失或内容不同才写入）。
        /// 严格拒绝含盘符、绝对路径或越出目标目录的 .. 路径，防止路径穿越写出目标目录之外。
        /// </summary>
        public static SoundSyncResult SyncSoundsToDirectory(
            System.Collections.Generic.IEnumerable<Models.FilterRule> rules,
            string? sourceFilterPath, string? soundRoot, string targetDir)
        {
            var result = new SoundSyncResult();
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                result.Errors.Add("目标音效目录为空。");
                return result;
            }

            var rootFull = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var seenTargets = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var action in rules.SelectMany(r => r.Actions).Where(a => a.IsSoundAction))
            {
                foreach (var raw in SplitPaths(action.ArgAt(0)))
                {
                    if (Poe2FilterEditor.Models.FilterCatalog.IsNone(raw))
                    {
                        continue;
                    }

                    var normalized = raw.Replace('\\', '/').Trim();
                    if (Path.IsPathRooted(normalized) || normalized.Contains(':') || normalized.StartsWith("..", StringComparison.Ordinal))
                    {
                        if (!string.IsNullOrEmpty(normalized)) result.SkippedUnsafePaths.Add(raw);
                        continue;
                    }

                    string destFull;
                    try
                    {
                        destFull = Path.GetFullPath(Path.Combine(rootFull, normalized.Replace('/', Path.DirectorySeparatorChar)));
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add($"{raw}: {ex.Message}");
                        continue;
                    }

                    if (!destFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        result.SkippedUnsafePaths.Add(raw);
                        continue;
                    }

                    if (!seenTargets.Add(destFull))
                    {
                        continue;
                    }

                    var source = Resolve(normalized, sourceFilterPath, soundRoot);
                    if (source == null || !File.Exists(source))
                    {
                        result.MissingSources.Add(normalized);
                        continue;
                    }

                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(destFull)!);
                        if (File.Exists(destFull) && SameContent(source, destFull))
                        {
                            result.UnchangedCount++;
                            continue;
                        }

                        File.Copy(source, destFull, overwrite: true);
                        result.CopiedCount++;
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add($"{normalized}: {ex.Message}");
                    }
                }
            }

            return result;
        }

        private static bool SameContent(string left, string right)
        {
            if (new FileInfo(left).Length != new FileInfo(right).Length)
            {
                return false;
            }

            var leftHash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(left));
            var rightHash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(right));
            return leftHash.AsSpan().SequenceEqual(rightHash);
        }
    }

    public sealed class SoundSyncResult
    {
        public int CopiedCount { get; set; }

        public int UnchangedCount { get; set; }

        public System.Collections.Generic.List<string> MissingSources { get; } = new();

        public System.Collections.Generic.List<string> SkippedUnsafePaths { get; } = new();

        public System.Collections.Generic.List<string> Errors { get; } = new();

        public string ToSummaryText()
        {
            var parts = new System.Collections.Generic.List<string>();
            if (CopiedCount > 0 || UnchangedCount > 0)
            {
                parts.Add($"音效已同步（新复制/更新 {CopiedCount} 个，未变化 {UnchangedCount} 个）");
            }

            if (MissingSources.Count > 0)
            {
                parts.Add($"有 {MissingSources.Count} 个音效源文件本地未找到未复制（{string.Join("、", MissingSources.Take(3))}）");
            }

            if (SkippedUnsafePaths.Count > 0)
            {
                parts.Add($"跳过 {SkippedUnsafePaths.Count} 个绝对或越界路径音效（未复制到目标目录外）");
            }

            if (Errors.Count > 0)
            {
                parts.Add($"音效复制失败 {Errors.Count} 项：{Errors[0]}");
            }

            return string.Join("；", parts);
        }
    }
}
