using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NKOnePrinter.App.ViewModels;

namespace NKOnePrinter.App.Controls
{
    /// <summary>A text box for \\host\printer with a list of computers and their printers. The keyboard focus stays in the text box.</summary>
    public partial class SharePathBox : UserControl
    {
        /// <summary>Shown when hovering the text box. A ToolTip on the control itself would also cover the list.</summary>
        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register("Description", typeof(string), typeof(SharePathBox));

        private bool _choosing;
        private Window _window;
        private ScrollViewer _page;

        public SharePathBox()
        {
            InitializeComponent();
            // The list is a window of its own, so it would stay behind when the box moves or disappears.
            Loaded += (s, e) => Watch();
            Unloaded += (s, e) => { CloseList(s, e); Unwatch(); };
            IsVisibleChanged += (s, e) => { if (!IsVisible) CloseList(s, EventArgs.Empty); };
        }

        public string Description { get { return (string)GetValue(DescriptionProperty); } set { SetValue(DescriptionProperty, value); } }

        private SharePathPickerViewModel Picker { get { return DataContext as SharePathPickerViewModel; } }

        private void Watch()
        {
            Unwatch(); // Loaded can come twice in a row.
            _window = Window.GetWindow(this);
            if (_window != null) _window.LocationChanged += CloseList;
            _page = PageScroller();
            if (_page != null) _page.ScrollChanged += Page_ScrollChanged;
        }

        private void Unwatch()
        {
            if (_window != null) _window.LocationChanged -= CloseList;
            if (_page != null) _page.ScrollChanged -= Page_ScrollChanged;
        }

        private ScrollViewer PageScroller()
        {
            DependencyObject parent = this;
            while (parent != null && !(parent is ScrollViewer)) parent = VisualTreeHelper.GetParent(parent);
            return (ScrollViewer)parent;
        }

        private void Page_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.OriginalSource == sender && e.VerticalChange != 0) CloseList(sender, e);
        }

        private void CloseList(object sender, EventArgs e)
        {
            if (Picker != null && Picker.IsOpen) Picker.Close();
        }

        private void PathBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!PathBox.IsKeyboardFocused)
            {
                // Select everything on the first click, so that typing replaces the old path.
                PathBox.Focus();
                PathBox.SelectAll();
                e.Handled = true;
            }
            if (!Picker.IsOpen) Picker.Open();
        }

        private void Arrow_Click(object sender, RoutedEventArgs e)
        {
            if (Picker.IsOpen)
            {
                Picker.Close();
                return;
            }
            PathBox.Focus();
            Picker.Open();
        }

        private void PathBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Text that the app filled in must not open the list.
            if (!_choosing && PathBox.IsKeyboardFocused) Picker.Typed(PathBox.Text);
        }

        private void PathBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Down:
                case Key.Up:
                    if (Picker.IsOpen) Picker.Move(e.Key == Key.Down ? 1 : -1); else Picker.Open();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    if (!Picker.IsOpen) return;
                    // Without a highlighted row, a typed computer name is the choice and a typed printer name stays as it is.
                    var row = Picker.Selected ?? (Picker.IsChoosingHost && Picker.Suggestions.Count == 1 ? Picker.Suggestions[0] : null);
                    if (row != null) Choose(row); else Picker.Close();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    if (!Picker.IsOpen) return;
                    Picker.Close();
                    e.Handled = true;
                    break;
            }
        }

        private void PathBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            CloseList(sender, e);
        }

        private void Item_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            Choose((SharePathSuggestion)((ListBoxItem)sender).DataContext);
            e.Handled = true;
        }

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
        }

        private void Choose(SharePathSuggestion suggestion)
        {
            _choosing = true;
            try { Picker.Choose(suggestion); }
            finally { _choosing = false; }
            PathBox.CaretIndex = PathBox.Text.Length;
        }
    }
}
