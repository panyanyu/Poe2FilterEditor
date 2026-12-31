using System;
using System.IO;
using System.Text;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 过滤器文件的读写：保留 BOM / 换行风格 / 编码，使用同目录唯一临时文件原子替换并生成 .bak 备份。
    /// </summary>
    public static class FilterFileService
    {
        static FilterFileService()
        {
            // .NET 8 默认不带 GBK/GB2312；国服老过滤器和部分编辑器会存成 ANSI。
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static string ComputeSha256Hex(string path)
        {
            var bytes = File.ReadAllBytes(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        }

        public static FilterDocument Load(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var (text, encoding, hasBom) = Decode(bytes);

            var document = FilterParser.Parse(text, path);
            document.Encoding = encoding;
            document.HasBom = hasBom;
            return document;
        }

        private static (string Text, Encoding Encoding, bool HasBom) Decode(byte[] bytes)
        {
            if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            {
                var enc = new UTF32Encoding(false, true, true);
                return (enc.GetString(bytes, 4, bytes.Length - 4), enc, true);
            }

            if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            {
                var enc = new UTF32Encoding(true, true, true);
                return (enc.GetString(bytes, 4, bytes.Length - 4), enc, true);
            }

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(true, true), true);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), new UnicodeEncoding(false, true), true);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), new UnicodeEncoding(true, true), true);
            }

            // 无 BOM：先按严格 UTF-8 解码，失败再用 GBK（国服老文件可能是 ANSI/GBK）
            try
            {
                var strict = new UTF8Encoding(false, true);
                return (strict.GetString(bytes), new UTF8Encoding(false), false);
            }
            catch (DecoderFallbackException)
            {
                try
                {
                    var ansi = Encoding.GetEncoding(936);
                    return (ansi.GetString(bytes), ansi, false);
                }
                catch
                {
                    return (new UTF8Encoding(false, false).GetString(bytes), new UTF8Encoding(false), false);
                }
            }
        }

        /// <summary>保存文档。返回 null 表示完全成功；非空字符串表示已保存成功但备份失败等需告知用户的非致命警告。</summary>
        public static string? Save(FilterDocument document, string path, bool normalizeOperators = false)
        {
            var text = FilterWriter.Write(document, normalizeOperators);
            var encoding = document.Encoding ?? new UTF8Encoding(false);
            var writeEncoding = CreateStrictWriteEncoding(encoding);

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var preamble = document.HasBom ? encoding.GetPreamble() : Array.Empty<byte>();
            var body = writeEncoding.GetBytes(text);
            var payload = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, payload, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, payload, preamble.Length, body.Length);

            var suffix = Guid.NewGuid().ToString("N");
            var tempPath = Path.Combine(directory ?? string.Empty, $".{Path.GetFileName(path)}.{suffix}.tmp");
            var backupTempPath = Path.Combine(directory ?? string.Empty, $".{Path.GetFileName(path)}.{suffix}.bak.tmp");
            string? warning = null;
            var hasBackupTemp = false;

            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(payload, 0, payload.Length);
                    stream.Flush(flushToDisk: true);
                }

                var targetExists = File.Exists(path);
                if (targetExists)
                {
                    try
                    {
                        File.Copy(path, backupTempPath, overwrite: false);
                        hasBackupTemp = true;
                    }
                    catch (Exception ex)
                    {
                        warning = $"文件已保存，但创建备份失败：{ex.Message}";
                    }
                }

                if (targetExists)
                {
                    try
                    {
                        File.Replace(tempPath, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Move(tempPath, path, overwrite: true);
                    }
                    catch (IOException) when (File.Exists(tempPath))
                    {
                        // MoveFileEx(REPLACE_EXISTING) 仍是同卷原子重命名，绝不退化成先删再 File.Copy。
                        File.Move(tempPath, path, overwrite: true);
                    }
                }
                else
                {
                    File.Move(tempPath, path);
                }

                if (hasBackupTemp)
                {
                    try
                    {
                        File.Move(backupTempPath, path + ".bak", overwrite: true);
                        hasBackupTemp = false;
                    }
                    catch (Exception ex)
                    {
                        warning ??= $"文件已保存，但更新 .bak 备份失败：{ex.Message}";
                    }
                }
            }
            finally
            {
                TryDeleteFile(tempPath);
                TryDeleteFile(backupTempPath);
            }

            document.FilePath = path;
            foreach (var rule in document.Rules)
            {
                if (FilterWriter.NeedsRegenerate(rule, normalizeOperators))
                {
                    var lines = FilterWriter.WriteRule(rule, normalizeOperators);
                    rule.OriginalLines.Clear();
                    rule.OriginalLines.AddRange(lines);
                }

                rule.IsModified = false;
                rule.OriginallyDisabled = rule.IsDisabled;
            }

            FilterWriter.UpdateLineNumbers(document, normalizeOperators);
            document.IsDirty = false;
            return warning;
        }

        private static Encoding CreateStrictWriteEncoding(Encoding encoding) =>
            encoding.CodePage switch
            {
                936 => Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback),
                65001 => new UTF8Encoding(encoding.GetPreamble().Length > 0, throwOnInvalidBytes: true),
                1200 => new UnicodeEncoding(false, encoding.GetPreamble().Length > 0),
                1201 => new UnicodeEncoding(true, encoding.GetPreamble().Length > 0),
                _ => encoding
            };

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 清理临时文件失败不影响主文件结果
            }
        }
    }
}
