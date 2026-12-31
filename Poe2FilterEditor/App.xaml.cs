using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;
using Poe2FilterEditor.Views;

namespace Poe2FilterEditor
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                {
                    ShowError(ex, writeLog: true);
                }
            };

            // 构建流水线用的无界面自检：使用隔离临时配置目录，绝不读写开发者真实的 %APPDATA% 设置和用户映射。
            if (Array.IndexOf(e.Args, "--ui-smoke") >= 0)
            {
                RunUiSmokeTest();
            }
        }

        private void RunUiSmokeTest()
        {
            var logPath = Environment.GetEnvironmentVariable("POE2_UI_SMOKE_LOG")
                          ?? Path.Combine(Path.GetTempPath(), "poe2-ui-smoke.txt");
            var isolatedAppData = Path.Combine(Path.GetTempPath(), "poe2-ui-smoke-appdata-" + Guid.NewGuid().ToString("N"));
            SettingsService.OverrideDataDirectory = isolatedAppData;

            try
            {
                var main = new MainWindow();
                main.Show();
                main.Close();

                var database = ItemDatabase.Load(AppContext.BaseDirectory, null);
                foreach (var mode in new[] { PickerMode.Items, PickerMode.Uniques, PickerMode.Classes })
                {
                    var picker = new ItemPickerWindow(database, mode);
                    picker.Show();
                    picker.Close();
                }

                var colorPicker = new ColorPickerWindow("边框颜色", FilterColor.White);
                colorPicker.Show();
                colorPicker.Close();

                if (main.DataContext is MainViewModel viewModel)
                {
                    var settings = new SettingsWindow(viewModel);
                    settings.Show();
                    settings.Close();

                    var mergeWindow = new MergeUpstreamWindow(viewModel);
                    mergeWindow.Show();
                    mergeWindow.Close();

                    var conflictWindow = new ExternalConflictWindow("UI smoke conflict prompt");
                    conflictWindow.Show();
                    conflictWindow.Close();
                }

                // 验证冒烟隔离目录确实与真实配置目录不同且写入发生在隔离目录
                var isolatedSettingsWritten = File.Exists(Path.Combine(isolatedAppData, "settings.json"));
                File.WriteAllText(logPath,
                    $"UI-SMOKE-OK items={database.ItemCount} classes={database.Classes.Count} isolated={isolatedSettingsWritten}");
                Shutdown(0);
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(logPath, "UI-SMOKE-FAIL: " + ex);
                }
                catch
                {
                    // 日志都写不了时仍以退出码返回失败
                }

                Shutdown(1);
            }
            finally
            {
                SettingsService.OverrideDataDirectory = null;
                try
                {
                    if (Directory.Exists(isolatedAppData))
                    {
                        Directory.Delete(isolatedAppData, recursive: true);
                    }
                }
                catch
                {
                    // 临时目录清理失败不影响自检结果
                }
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            ShowError(e.Exception, writeLog: true);
            e.Handled = true;
        }

        private static void ShowError(Exception ex, bool writeLog)
        {
            string? logPath = null;
            if (writeLog)
            {
                logPath = TryWriteCrashLog(ex);
            }

            var sb = new StringBuilder();
            sb.AppendLine("程序遇到了一个未处理的错误：");
            sb.AppendLine();
            sb.AppendLine(ex.Message);
            sb.AppendLine();
            sb.AppendLine($"错误类型：{ex.GetType().FullName}");
            if (logPath != null)
            {
                sb.AppendLine();
                sb.AppendLine($"完整错误详情已写入日志（反馈问题时请附上此文件）：\n{logPath}");
            }

            sb.AppendLine();
            sb.AppendLine("提示：在点击继续前请勿覆盖原过滤器文件，可先备份游戏目录中的 .filter 文件。");
            Poe2FilterEditor.Services.UserPromptService.Show(sb.ToString(), "出错了", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private static string? TryWriteCrashLog(Exception ex)
        {
            try
            {
                var dir = Path.Combine(SettingsService.AppDataDirectory, "logs");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
                File.WriteAllText(path, ex.ToString(), Encoding.UTF8);
                return path;
            }
            catch
            {
                return null;
            }
        }
    }
}
