using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

// 测试项目共享 STA Dispatcher、Application.Current.Windows 与静态 UserPromptService.Handler，
// 禁用 xUnit 测试级并行可防止消息泵重入与并行清理互相关闭窗口（测试总时长仍在几十秒内）。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Poe2FilterEditor.Tests
{
    /// <summary>共享单例 STA + Dispatcher 消息泵，所有真实窗口测试都在同一线程运行，避免跨线程资源访问。</summary>
    internal static class WpfTestHost
    {
        private static Dispatcher _dispatcher = null!;
        private static readonly TaskCompletionSource<bool> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

        static WpfTestHost()
        {
            EnsureNonModalPrompts();
            var thread = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                EnsureApplicationOnThread();
                Ready.SetResult(true);
                Dispatcher.Run();
            })
            {
                IsBackground = true
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Ready.Task.Wait(TimeSpan.FromSeconds(15));
        }

        private static void EnsureApplicationOnThread()
        {
            if (Application.Current == null)
            {
                var app = new Application
                {
                    // 防止关闭最后一个测试窗口时自动 Shutdown 并清空 Application.Current
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Poe2FilterEditor;component/Themes/Dark.xaml")
                });
            }
            else
            {
                Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                if (Application.Current.Resources.MergedDictionaries.Count == 0)
                {
                    Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/Poe2FilterEditor;component/Themes/Dark.xaml")
                    });
                }
            }
        }

        public static void EnsureNonModalPrompts()
        {
            Poe2FilterEditor.Services.UserPromptService.Handler = (_, _, _, buttons, _) => buttons switch
            {
                MessageBoxButton.YesNo => MessageBoxResult.Yes,
                MessageBoxButton.YesNoCancel => MessageBoxResult.No,
                MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
                _ => MessageBoxResult.OK
            };
        }

        public static void Invoke(Action action)
        {
            _dispatcher.Invoke(() =>
            {
                try
                {
                    EnsureApplicationOnThread();
                    action();
                }
                catch (Exception ex)
                {
                    ExceptionDispatchInfo.Capture(ex).Throw();
                }
            });
        }

        public static T Invoke<T>(Func<T> func)
        {
            return _dispatcher.Invoke(() =>
            {
                try
                {
                    return func();
                }
                catch (Exception ex)
                {
                    ExceptionDispatchInfo.Capture(ex).Throw();
                    throw;
                }
            });
        }

        public static void Pump(TimeSpan duration)
        {
            Invoke(() =>
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer(duration, DispatcherPriority.Background, (_, _) =>
                {
                    frame.Continue = false;
                }, _dispatcher);
                timer.Start();
                Dispatcher.PushFrame(frame);
                timer.Stop();
            });
        }
    }
}
