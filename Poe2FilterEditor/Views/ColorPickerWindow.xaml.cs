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

        private bool _syncing;

        public ColorPickerWindow(string title, FilterColor initial)
        {
            InitializeComponent();
            Infrastructure.WindowChromeHelper.ApplyDarkTitleBar(this);

            HeaderText.Text = title;
            Title = title;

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

        private void OnChannelLostFocus(object sender, RoutedEventArgs e) => TryApplyChannels();

        private void OnChannelKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TryApplyChannels();
                e.Handled = true;
            }
        }

        private void TryApplyChannels()
        {
            if (_syncing)
            {
                return;
            }

            if (byte.TryParse(RValue.Text, out var r) && byte.TryParse(GValue.Text, out var g)
                && byte.TryParse(BValue.Text, out var b) && byte.TryParse(AValue.Text, out var a))
            {
                ApplyColor(new FilterColor(r, g, b, a), true);
            }
            else
            {
                ApplyColor(SelectedColor, true);
            }
        }

        private void OnHexLostFocus(object sender, RoutedEventArgs e) => TryApplyHex();

        private void OnHexKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TryApplyHex();
            }
        }

        private void TryApplyHex()
        {
            if (FilterColor.TryParse(HexBox.Text, out var color))
            {
                ApplyColor(color, updateHex: false);
                HexBox.Text = color.ToHexText();
            }
            else
            {
                HexBox.Text = SelectedColor.ToHexText();
            }
        }

        private void OnConfirm(object sender, RoutedEventArgs e)
        {
            TryApplyChannels();
            SelectedColor = new FilterColor((byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value, (byte)ASlider.Value);
            DialogResult = true;
        }

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}
