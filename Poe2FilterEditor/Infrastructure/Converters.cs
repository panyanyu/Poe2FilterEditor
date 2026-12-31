using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Poe2FilterEditor.Infrastructure
{
    /// <summary>
    /// bool → Visibility，参数为 "invert" 时取反。
    /// </summary>
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var flag = value is bool b && b;
            if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase))
            {
                flag = !flag;
            }

            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>
    /// null / 空字符串 → Collapsed，参数为 "invert" 时反向。
    /// </summary>
    public sealed class NullToVisibilityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var hasValue = value != null && !(value is string s && s.Length == 0);
            if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase))
            {
                hasValue = !hasValue;
            }

            return hasValue ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public sealed class InverseBoolConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => !(value is bool b && b);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => !(value is bool b && b);
    }

    /// <summary>
    /// Color → SolidColorBrush（用于色块显示）。
    /// </summary>
    public sealed class ColorToBrushConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }

            return Brushes.Transparent;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is SolidColorBrush brush)
            {
                return brush.Color;
            }

            return Colors.Transparent;
        }
    }

    /// <summary>
    /// 数值 → 是否等于 ConverterParameter（用于 RadioButton 绑定枚举）。
    /// </summary>
    public sealed class EnumMatchConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value == null || parameter == null)
            {
                return false;
            }

            return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool b && b && parameter != null)
            {
                if (targetType.IsEnum)
                {
                    return Enum.Parse(targetType, parameter.ToString()!, true);
                }

            }

            return Binding.DoNothing;
        }
    }

    /// <summary>
    /// bool → 画笔，ConverterParameter 形如 "#E0B94B|#6B6156"。
    /// </summary>
    public sealed class BoolToBrushConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var flag = value is bool b && b;
            var spec = parameter as string;
            if (string.IsNullOrWhiteSpace(spec))
            {
                return flag ? Brushes.White : Brushes.Gray;
            }

            var parts = spec.Split('|');
            var text = flag ? parts[0] : (parts.Length > 1 ? parts[1] : parts[0]);
            try
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(text)!);
                brush.Freeze();
                return brush;
            }
            catch
            {
                return Brushes.White;
            }
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>十六进制颜色字符串（如 #E53935）→ 画刷（用于下拉色点）。</summary>
    public sealed class HexToBrushConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is string hex && !string.IsNullOrWhiteSpace(hex))
            {
                try
                {
                    var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
                    brush.Freeze();
                    return brush;
                }
                catch
                {
                    // 落到默认透明
                }
            }

            return Brushes.Transparent;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>MinimapIcon 形状英文名 → 矢量图形（用于图标下拉和常驻预览）。</summary>
    public sealed class MinimapShapeConverter : IValueConverter
    {
        private static readonly Dictionary<string, Geometry> Shapes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Circle"] = Geometry.Parse("M 10 1.5 A 8.5 8.5 0 1 0 10 18.5 A 8.5 8.5 0 1 0 10 1.5 Z"),
            ["Diamond"] = Geometry.Parse("M 10 1 L 19 10 L 10 19 L 1 10 Z"),
            ["Hexagon"] = Geometry.Parse("M 10 1 L 18 5.5 L 18 14.5 L 10 19 L 2 14.5 L 2 5.5 Z"),
            ["Square"] = Geometry.Parse("M 2.5 2.5 L 17.5 2.5 L 17.5 17.5 L 2.5 17.5 Z"),
            ["Star"] = Geometry.Parse("M 10 1 L 12.6 7 L 19 7.5 L 14.2 12 L 15.8 18.5 L 10 15 L 4.2 18.5 L 5.8 12 L 1 7.5 L 7.4 7 Z"),
            ["Triangle"] = Geometry.Parse("M 10 2 L 19 18 L 1 18 Z"),
            ["Cross"] = Geometry.Parse("M 7 1 L 13 1 L 13 7 L 19 7 L 19 13 L 13 13 L 13 19 L 7 19 L 7 13 L 1 13 L 1 7 L 7 7 Z"),
            ["Moon"] = Geometry.Parse("M 14.5 1.8 A 8.5 8.5 0 1 0 18.2 15.5 A 6.8 6.8 0 1 1 14.5 1.8 Z"),
            ["Pentagon"] = Geometry.Parse("M 10 1 L 19 7.5 L 15.5 18 L 4.5 18 L 1 7.5 Z"),
            ["UpsideDownHouse"] = Geometry.Parse("M 10 19 L 19 9 L 15 9 L 15 1.5 L 5 1.5 L 5 9 L 1 9 Z"),
            ["Kite"] = Geometry.Parse("M 10 1 L 18 8 L 10 19 L 2 8 Z"),
            ["Raindrop"] = Geometry.Parse("M 10 1.5 C 13 6 17 10 17 13.5 A 7 7 0 1 1 3 13.5 C 3 10 7 6 10 1.5 Z")
        };

        static MinimapShapeConverter()
        {
            foreach (var key in Shapes.Keys.ToList())
            {
                Shapes[key].Freeze();
            }
        }

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var key = value as string ?? string.Empty;
            return Shapes.TryGetValue(key, out var geometry) ? geometry : Shapes["Circle"];
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
