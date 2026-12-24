using System.Windows.Controls;

namespace NKOnePrinter.App.Views
{
    public partial class FixPage : UserControl
    {
        public FixPage()
        {
            InitializeComponent();
            // Each guide starts at its first step.
            GuideScroll.IsVisibleChanged += (s, e) => GuideScroll.ScrollToTop();
        }
    }
}
