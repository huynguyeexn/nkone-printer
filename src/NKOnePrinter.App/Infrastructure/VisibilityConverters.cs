using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace NKOnePrinter.App.Infrastructure
{
    /// <summary>Hides an element that has nothing to show: null, an empty text or zero.</summary>
    public class PresenceToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool empty = value == null || value.Equals(0) || value.Equals(string.Empty);
            return empty ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>Shows an element only while a number has one of the values in the parameter, such as "1" or "1|2".</summary>
    public class IntToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Array.IndexOf(((string)parameter).Split('|'), System.Convert.ToString(value, CultureInfo.InvariantCulture)) >= 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
