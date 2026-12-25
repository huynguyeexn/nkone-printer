using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NKOnePrinter.App.Controls
{
    /// <summary>One line of information. Only what is placed inside it, at the right end, can be clicked.</summary>
    public class InfoRow : ContentControl
    {
        public static readonly DependencyProperty StateProperty = DependencyProperty.Register("State", typeof(string), typeof(InfoRow));
        public static readonly DependencyProperty StateBrushProperty = DependencyProperty.Register("StateBrush", typeof(Brush), typeof(InfoRow));
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register("Title", typeof(string), typeof(InfoRow));
        public static readonly DependencyProperty DetailProperty = DependencyProperty.Register("Detail", typeof(string), typeof(InfoRow));
        public static readonly DependencyProperty NoteProperty = DependencyProperty.Register("Note", typeof(string), typeof(InfoRow));
        public static readonly DependencyProperty FadedProperty = DependencyProperty.Register("Faded", typeof(string), typeof(InfoRow));

        public string State { get { return (string)GetValue(StateProperty); } set { SetValue(StateProperty, value); } }
        public Brush StateBrush { get { return (Brush)GetValue(StateBrushProperty); } set { SetValue(StateBrushProperty, value); } }
        public string Title { get { return (string)GetValue(TitleProperty); } set { SetValue(TitleProperty, value); } }
        public string Detail { get { return (string)GetValue(DetailProperty); } set { SetValue(DetailProperty, value); } }
        public string Note { get { return (string)GetValue(NoteProperty); } set { SetValue(NoteProperty, value); } }
        /// <summary>Something that is there but cannot be used, under the detail.</summary>
        public string Faded { get { return (string)GetValue(FadedProperty); } set { SetValue(FadedProperty, value); } }
    }
}
