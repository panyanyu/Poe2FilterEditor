using System.IO;
using System.Linq;
using System.Windows;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Views
{
    public partial class MergeUpstreamWindow : Window
    {
        private readonly MainViewModel _vm;
        private FilterMergePlan? _plan;
        private string? _upstreamPath;

        private readonly bool _isDialog;

        public MergeUpstreamWindow(MainViewModel vm, string? initialUpstreamPath = null, bool isDialog = false)
        {
            _isDialog = isDialog;
            InitializeComponent();
            WindowChromeHelper.ApplyDarkTitleBar(this);
            _vm = vm;

            if (!string.IsNullOrWhiteSpace(initialUpstreamPath))
            {
                LoadUpstreamFile(initialUpstreamPath!);
            }
            else if (!string.IsNullOrEmpty(vm.GetCurrentBaselineText()))
            {
                SubSummaryText.Text = "已找到当前工作文件的基线快照（首次打开时的原始版本）。点击左上方「选择上游新版 .filter…」即可开始三方对比。";
            }
            else
            {
                SubSummaryText.Text = "未找到已有基线快照：选择上游文件时会以当前工作文档作为参考基线（并给出提示）。";
            }
        }

        public FilterMergePlan? CurrentPlan => _plan;

        public void LoadUpstreamFile(string path)
        {
            var plan = _vm.PrepareMergePlanFromFile(path, out var error, out var usedFallbackBaseline);
            if (plan == null)
            {
                UserPromptService.Show($"读取或对比上游文件失败：{error}", "合并对比失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _upstreamPath = path;
            UpstreamPathText.Text = path;
            UpstreamPathText.ToolTip = path;
            LoadPlan(plan, usedFallbackBaseline);
        }

        /// <summary>直接载入已计算好的三方对比计划（也供自动化交互测试注入计划）。</summary>
        public void LoadPlan(FilterMergePlan plan, bool usedFallbackBaseline = false)
        {
            _plan = plan;
            DiffList.ItemsSource = plan.Items;
            SummaryText.Text = plan.SummaryText;
            SubSummaryText.Text = (usedFallbackBaseline
                    ? "注意：未找到首次打开快照，本次以当前文档作为基线参考（请仔细核对上方差异项）。"
                    : plan.ConflictCountText)
                + "  若列表为空且点击确认，将直接载入上游新版与自动合并结果。";

            BottomStatusText.Text = plan.Items.Count == 0
                ? "没有需要手动拍板的冲突/差异项；可直接确认。"
                : $"共 {plan.Items.Count} 条待确认差异（其中双方冲突 {plan.Items.Count(i => i.IsConflict)} 条），单击列表行查看右侧文本对照。";

            if (plan.Items.Count > 0)
            {
                DiffList.SelectedIndex = 0;
            }
            else
            {
                MineBox.Text = string.Empty;
                UpstreamBox.Text = string.Empty;
                BaselineBox.Text = string.Empty;
            }
        }

        private void OnPickUpstreamFile(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择刚下载的新版上游过滤器",
                Filter = "过滤器文件 (*.filter)|*.filter|所有文件 (*.*)|*.*",
                CheckFileExists = true
            };

            var initialDir = _upstreamPath != null
                ? Path.GetDirectoryName(_upstreamPath)
                : !string.IsNullOrEmpty(_vm.Document.FilePath) ? Path.GetDirectoryName(_vm.Document.FilePath) : _vm.Settings.LastDirectory;
            if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
            {
                dialog.InitialDirectory = initialDir;
            }

            if (dialog.ShowDialog() == true)
            {
                LoadUpstreamFile(dialog.FileName);
            }
        }

        private void OnAllUseMine(object sender, RoutedEventArgs e)
        {
            if (_plan == null) return;
            foreach (var item in _plan.Items) item.Choice = MergeChoices.UseMine;
        }

        private void OnAllUseUpstream(object sender, RoutedEventArgs e)
        {
            if (_plan == null) return;
            foreach (var item in _plan.Items) item.Choice = MergeChoices.UseUpstream;
        }

        private void OnDiffSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (DiffList.SelectedItem is not MergePlanItem item)
            {
                MineBox.Text = string.Empty;
                UpstreamBox.Text = string.Empty;
                BaselineBox.Text = string.Empty;
                return;
            }

            MineBox.Text = item.MineText;
            UpstreamBox.Text = item.UpstreamText;
            BaselineBox.Text = string.IsNullOrEmpty(item.BaselineText) ? "（基线中原本没有这条规则）" : item.BaselineText;
        }

        public bool ConfirmMerge()
        {
            if (_plan == null)
            {
                return false;
            }

            _vm.ApplyMergePlan(_plan);
            return true;
        }

        private void OnConfirmMerge(object sender, RoutedEventArgs e)
        {
            if (_plan == null)
            {
                UserPromptService.Show("请先选择上游新版 .filter 文件以生成三方对比计划。", "尚未选择上游文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (ConfirmMerge())
            {
                if (_isDialog)
                {
                    DialogResult = true;
                }
                else
                {
                    Close();
                }
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
