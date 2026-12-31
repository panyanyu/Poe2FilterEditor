using System.Windows;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Views
{
    public partial class ExternalConflictWindow : Window
    {
        public ExternalConflictWindow(string message)
        {
            InitializeComponent();
            WindowChromeHelper.ApplyDarkTitleBar(this);
            MessageText.Text = message;
        }

        public MainViewModel.ExternalSaveDecision Decision { get; private set; } = MainViewModel.ExternalSaveDecision.Cancel;

        public static MainViewModel.ExternalSaveDecision Prompt(Window? owner, string message)
        {
            var window = new ExternalConflictWindow(message);
            if (owner != null)
            {
                window.Owner = owner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            return window.ShowDialog() == true ? window.Decision : MainViewModel.ExternalSaveDecision.Cancel;
        }

        private void Choose(MainViewModel.ExternalSaveDecision decision)
        {
            Decision = decision;
            DialogResult = true;
        }

        private void OnOverwrite(object sender, RoutedEventArgs e) => Choose(MainViewModel.ExternalSaveDecision.Overwrite);

        private void OnReload(object sender, RoutedEventArgs e) => Choose(MainViewModel.ExternalSaveDecision.Reload);

        private void OnSaveAs(object sender, RoutedEventArgs e) => Choose(MainViewModel.ExternalSaveDecision.SaveAs);

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
