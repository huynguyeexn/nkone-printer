using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.App.Infrastructure
{
    public class StatusToBrushConverter : IValueConverter
    {
        private static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(45, 106, 79));      // Deep Forest Success #2D6A4F
        private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(180, 83, 9));     // Material Amber #B45309
        private static readonly Brush ErrBrush = new SolidColorBrush(Color.FromRgb(185, 28, 28));     // Material Red #B91C1C
        private static readonly Brush RunBrush = new SolidColorBrush(Color.FromRgb(27, 67, 50));      // Deep Forest #1B4332
        private static readonly Brush NeutralBrush = new SolidColorBrush(Color.FromRgb(95, 115, 104));

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is CheckStatus)
            {
                switch ((CheckStatus)value)
                {
                    case CheckStatus.Ok: return OkBrush;
                    case CheckStatus.Warning: return WarnBrush;
                    case CheckStatus.Error: return ErrBrush;
                    case CheckStatus.Running: return RunBrush;
                    default: return NeutralBrush;
                }
            }
            return NeutralBrush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class StatusToLabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is CheckStatus)
            {
                switch ((CheckStatus)value)
                {
                    case CheckStatus.Ok: return "✓ Đạt";
                    case CheckStatus.Warning: return "⚠ Cảnh báo";
                    case CheckStatus.Error: return "✕ Lỗi";
                    case CheckStatus.Running: return "● Đang chạy";
                    case CheckStatus.Skipped: return "– Bỏ qua";
                    default: return "Chờ";
                }
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class StuckBoolToLabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool && (bool)value)
                return "TREO (Size=0)";
            return "Bình thường";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class StuckBoolToBrushConverter : IValueConverter
    {
        private static readonly Brush StuckBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
        private static readonly Brush NormalBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (value is bool && (bool)value) ? StuckBrush : NormalBrush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool flag = value is bool && (bool)value;
            if (parameter != null && parameter.ToString().Equals("Invert", StringComparison.OrdinalIgnoreCase))
                flag = !flag;
            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class LogLineToBrushConverter : IValueConverter
    {
        // High-contrast Light Mode log colors on #FAFDFB surface
        private static readonly Brush RunningBrush = new SolidColorBrush(Color.FromRgb(180, 83, 9));   // Amber #B45309
        private static readonly Brush DoneBrush = new SolidColorBrush(Color.FromRgb(27, 107, 69));     // Forest Green #1B6B45
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(185, 28, 28));    // Material Red #B91C1C
        private static readonly Brush RegBrush = new SolidColorBrush(Color.FromRgb(15, 118, 110));     // Deep Teal #0F766E
        private static readonly Brush DefaultBrush = new SolidColorBrush(Color.FromRgb(30, 46, 38));   // Deep Ink #1E2E26

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string line = value as string;
            if (string.IsNullOrEmpty(line)) return DefaultBrush;

            if (line.IndexOf("[RUNNING]", StringComparison.OrdinalIgnoreCase) >= 0) return RunningBrush;
            if (line.IndexOf("[LỖI]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("[ERR]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("[CMD-ERR]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("[TIMEOUT]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("[EXIT=", StringComparison.OrdinalIgnoreCase) >= 0) return ErrorBrush;
            if (line.IndexOf("[DONE]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("[OK]", StringComparison.OrdinalIgnoreCase) >= 0) return DoneBrush;
            if (line.IndexOf("[REG-SET]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("[REG-DEL]", StringComparison.OrdinalIgnoreCase) >= 0) return RegBrush;

            return DefaultBrush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    public class IntEqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int current;
            int target;
            if (value != null && parameter != null &&
                int.TryParse(value.ToString(), out current) &&
                int.TryParse(parameter.ToString(), out target))
            {
                return current == target;
            }
            return false;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int target;
            if (value is bool && (bool)value && parameter != null && int.TryParse(parameter.ToString(), out target))
            {
                return target;
            }
            return Binding.DoNothing;
        }
    }
}
