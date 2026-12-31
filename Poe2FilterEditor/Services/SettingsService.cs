using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 用户设置与应用数据目录（默认 %APPDATA%\Poe2FilterEditor，测试 / UI 自检可通过 OverrideDataDirectory 隔离）。
    /// </summary>
    public static class SettingsService
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string? OverrideDataDirectory { get; set; }

        public static string AppDataDirectory =>
            OverrideDataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Poe2FilterEditor");

        public static string SettingsFile => Path.Combine(AppDataDirectory, "settings.json");

        public static string DefaultUserMappingFile => Path.Combine(AppDataDirectory, "items.user.json");

        public static string BaselinesDirectory => Path.Combine(AppDataDirectory, "baselines");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var json = File.ReadAllText(SettingsFile, Encoding.UTF8);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
                    if (settings != null)
                    {
                        settings.CollapsedSectionKeys ??= new System.Collections.Generic.List<string>();
                        settings.CollapsedSectionLines ??= new System.Collections.Generic.List<int>();
                        if (!IsValidWindowDimension(settings.WindowWidth) || !IsValidWindowDimension(settings.WindowHeight))
                        {
                            settings.WindowWidth = 1440;
                            settings.WindowHeight = 900;
                        }
                        return settings;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"读取设置失败：{ex.Message}");
            }

            return new AppSettings();
        }

        private static bool IsValidWindowDimension(double value) => double.IsFinite(value) && value > 0;

        /// <summary>原子写入设置，避免中途断电/异常写坏半个 JSON。返回是否成功。</summary>
        public static bool Save(AppSettings settings)
        {
            var temp = SettingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(AppDataDirectory);
                File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options), new UTF8Encoding(false));
                File.Move(temp, SettingsFile, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"保存设置失败：{ex.Message}");
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }
                }
                catch
                {
                    // 忽略临时文件清理失败
                }
            }
        }
    }
}
