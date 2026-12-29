using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Views
{
    public partial class ColorPickerWindow : Window
    {
        private static readonly string[] Presets =
        {
            "#FF0000", "#FF7800", "#FFD700", "#FFFF00", "#7CFF4D", "#00FF7F", "#00E5C0", "#00C8FF",
            "#3B82F6", "#6B4FA0", "#B24BD8", "#FF4FA3", "#FFFFFF", "#E8E2D6", "#9A9086", "#5A5048",
            "#2A241C", "#120F0D", "#C9A227", "#E0B94B", "#8E2C2C", "#B23A3A", "#3E8E63", "#1E3A5F"
        };

        private static readonly string[] PresetNames =
        {
            "纯红", "通货橙", "传奇金", "亮黄", "嫩绿", "翡翠绿", "高价值青", "天空蓝",
            "深蓝", "深紫", "紫晶", "品红", "纯白", "骨白", "暖灰", "暗灰",
            "深棕底", "近黑底", "暗金", "亮金", "暗红底", "砖红", "翠绿底", "藏青底"
        };

        private static readonly SolidColorBrush ErrorBorderBrush = CreateErrorBrush();
        private readonly Brush _defaultInputBorderBrush;
        private bool _syncing;

        private static SolidColorBrush CreateErrorBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xE0, 0x64, 0x5A));
            brush.Freeze();
            return brush;
        }

        public ColorPickerWindow(string title, FilterColor initial)
        {
            InitializeComponent();
            Infrastructure.WindowChromeHelper.ApplyDarkTitleBar(this);

            HeaderText.Text = title;
            Title = title;
            _defaultInputBorderBrush = HexBox.BorderBrush;

            BuildPresets();
            ApplyColor(initial, updateHex: true);
        }

        public FilterColor SelectedColor { get; private set; }

        private void BuildPresets()
        {
            for (var i = 0; i < Presets.Length; i++)
            {
                var preset = Presets[i];
                var color = (Color)ColorConverter.ConvertFromString(preset)!;
                var button = new Button
                {
                    Width = 34,
                    Height = 26,
                    Margin = new Thickness(0, 0, 6, 6),
                    Tag = preset,
                    ToolTip = $"{PresetNames[i]}  {preset}（保留当前透明度）",
                    Cursor = Cursors.Hand,
                    Style = (Style)FindResource("SwatchButton")
                };

                var brush = new SolidColorBrush(color);
                brush.Freeze();
                button.Background = brush;
                button.Click += (_, _) => ApplyColor(new FilterColor(color.R, color.G, color.B, (byte)ASlider.Value), true);
                PresetPanel.Children.Add(button);
            }
        }

        private void ApplyColor(FilterColor color, bool updateHex)
        {
            _syncing = true;
            try
            {
                RSlider.Value = color.R;
                GSlider.Value = color.G;
                BSlider.Value = color.B;
                ASlider.Value = color.A;

                RValue.Text = color.R.ToString();
                GValue.Text = color.G.ToString();
                BValue.Text = color.B.ToString();
                AValue.Text = color.A.ToString();

                var brush = color.ToBrush();
                PreviewBorder.Background = brush;
                PreviewText.Foreground = Luminance(color) > 150 ? Brushes.Black : Brushes.White;
                PreviewText.Text = $"样例文本  {color.ToRgbText()}";

                if (updateHex)
                {
                    HexBox.Text = color.ToHexText();
                }

                SelectedColor = color;
                HexBox.BorderBrush = _defaultInputBorderBrush;
            }
            finally
            {
                _syncing = false;
            }
        }

        private static double Luminance(FilterColor color) => 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;

        private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_syncing)
            {
                return;
            }

            ApplyColor(new FilterColor((byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value, (byte)ASlider.Value), true);
        }

        private void OnChannelLostFocus(object sender, RoutedEventArgs e)
        {
            // 点击「确定」按钮时不在这里回退非法值，留给 OnConfirm 拦截并提示，避免静默关窗丢修改。
            if (Keyboard.FocusedElement is Button)
            {
                return;
            }

            TryApplyChannels(revertOnFailure: true);
        }

        private void OnChannelKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TryApplyChannels(revertOnFailure: false);
                e.Handled = true;
            }
        }

        private bool TryApplyChannels(bool revertOnFailure)
        {
            if (_syncing)
            {
                return true;
            }

            if (byte.TryParse(RValue.Text, out var r) && byte.TryParse(GValue.Text, out var g)
                && byte.TryParse(BValue.Text, out var b) && byte.TryParse(AValue.Text, out var a))
            {
                ApplyColor(new FilterColor(r, g, b, a), true);
                return true;
            }

            if (revertOnFailure)
            {
                ApplyColor(SelectedColor, true);
            }

            return false;
        }

        private void OnHexLostFocus(object sender, RoutedEventArgs e)
        {
            if (Keyboard.FocusedElement is Button)
            {
                return;
            }

            TryApplyHex(revertOnFailure: true);
        }

        private void OnHexKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                // 回车只应用颜色并保留窗口，让用户检查预览后再决定是否点「确定」。
                TryApplyHexInput();
                e.Handled = true;
            }
        }

        private bool TryApplyHex(bool revertOnFailure)
        {
            if (_syncing)
            {
                return true;
            }

            if (FilterColor.TryParse(HexBox.Text, out var color))
            {
                ApplyColor(color, updateHex: false);
                HexBox.Text = color.ToHexText();
                return true;
            }

            HexBox.BorderBrush = ErrorBorderBrush;
            if (revertOnFailure)
            {
                HexBox.Text = SelectedColor.ToHexText();
                HexBox.BorderBrush = _defaultInputBorderBrush;
            }

            return false;
        }

        private void OnConfirm(object sender, RoutedEventArgs e)
        {
            if (TryConfirm(out var errorMessage))
            {
                DialogResult = true;
            }
            else if (errorMessage != null)
            {
                Poe2FilterEditor.Services.UserPromptService.Show(this, errorMessage, "颜色输入无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>纯校验并更新 SelectedColor（不弹窗、不改 DialogResult），供确定按钮与自动化测试调用。</summary>
        internal bool TryConfirm(out string? errorMessage)
        {
            // 先处理 HEX（若改过），再校验通道；否则旧通道文本会把刚输入的 HEX 覆盖回去。
            if (!HexBox.Text.Trim().Equals(SelectedColor.ToHexText(), System.StringComparison.OrdinalIgnoreCase))
            {
                if (!TryApplyHex(revertOnFailure: false))
                {
                    errorMessage = "HEX 颜色格式无效。支持 #RRGGBB（如 #FF7800）或 #AARRGGBB。";
                    return false;
                }
            }

            if (!TryApplyChannels(revertOnFailure: false))
            {
                errorMessage = "R/G/B/A 通道必须是 0~255 的整数，请修正后再点确定。";
                return false;
            }

            errorMessage = null;
            SelectedColor = new FilterColor((byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value, (byte)ASlider.Value);
            return true;
        }

        internal bool TryApplyHexInput() => TryApplyHex(revertOnFailure: false);

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
