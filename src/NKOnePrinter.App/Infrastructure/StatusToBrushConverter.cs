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
        private static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));
        private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));
        private static readonly Brush ErrBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
        private static readonly Brush RunBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
        private static readonly Brush NeutralBrush = new SolidColorBrush(Color.FromRgb(100, 116, 139));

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
        private static readonly Brush RunningBrush = new SolidColorBrush(Color.FromRgb(253, 224, 71)); // Yellow
        private static readonly Brush DoneBrush = new SolidColorBrush(Color.FromRgb(74, 222, 128));    // Green
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(248, 113, 113));  // Red
        private static readonly Brush RegBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));     // Cyan
        private static readonly Brush DefaultBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240));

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
