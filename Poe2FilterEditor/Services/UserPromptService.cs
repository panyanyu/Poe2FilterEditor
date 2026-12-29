using System.Windows;

namespace Poe2FilterEditor.Services
{
    /// <summary>
    /// 统一消息框入口：正常运行直接弹系统 MessageBox；自动化测试可注入 Handler，确保 CI 绝不卡在模态弹窗上。
    /// </summary>
    public static class UserPromptService
    {
        public static Func<Window?, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult>? Handler { get; set; }

        public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption,
            MessageBoxButton button, MessageBoxImage icon)
        {
            if (Handler != null)
            {
                return Handler(owner, messageBoxText, caption, button, icon);
            }

            return owner != null
                ? MessageBox.Show(owner, messageBoxText, caption, button, icon)
                : MessageBox.Show(messageBoxText, caption, button, icon);
        }

        public static MessageBoxResult Show(string messageBoxText, string caption,
            MessageBoxButton button, MessageBoxImage icon) =>
            Show(null, messageBoxText, caption, button, icon);

        public static MessageBoxResult Show(string messageBoxText, string caption) =>
            Show(null, messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None);

        public static MessageBoxResult Show(string messageBoxText) =>
            Show(null, messageBoxText, string.Empty, MessageBoxButton.OK, MessageBoxImage.None);
    }
}
