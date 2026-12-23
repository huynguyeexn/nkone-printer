using System;
using System.Globalization;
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

    public class BoolToStatusBrushConverter : IValueConverter
    {
        private static readonly Brush TrueBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));
        private static readonly Brush FalseBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool)
            {
                return (bool)value ? TrueBrush : FalseBrush;
            }
            return FalseBrush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
