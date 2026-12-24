using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Input;
using NKOnePrinter.App.Infrastructure;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.App.ViewModels
{
    /// <summary>Step-by-step guides for what the app cannot repair by itself.</summary>
    public partial class MainViewModel
    {
        private int _guideReturnPage;
        private int _guideReturnTab;

        public List<ManualGuide> PrinterGuides { get; private set; }
        public List<ManualGuide> WindowsGuides { get; private set; }
        public ICommand ShowGuideCommand { get; private set; }
        public ICommand CloseGuideCommand { get; private set; }
        public ICommand OpenGuideToolCommand { get; private set; }
        public ICommand OpenGuideLinkCommand { get; private set; }

        private ManualGuide _selectedGuide;
        /// <summary>The open guide, or null while the list is shown.</summary>
        public ManualGuide SelectedGuide
        {
            get { return _selectedGuide; }
            set { _selectedGuide = value; OnPropertyChanged(); OnPropertyChanged("IsGuideListShown"); }
        }
        public bool IsGuideListShown { get { return SelectedGuide == null; } }

        private void InitGuides()
        {
            PrinterGuides = ManualGuideCatalog.All.Where(g => g.IsAtPrinter).ToList();
            WindowsGuides = ManualGuideCatalog.All.Where(g => !g.IsAtPrinter).ToList();
            ShowGuideCommand = new RelayCommand(id => ShowGuide((GuideId)id));
            CloseGuideCommand = new RelayCommand(CloseGuide);
            OpenGuideToolCommand = new RelayCommand(tool => OpenGuideTool((GuideTool)tool));
            OpenGuideLinkCommand = new RelayCommand(link => OpenAsDesktopUser(((GuideLink)link).Url));
        }

        private void ShowGuide(GuideId id)
        {
            _guideReturnPage = SelectedPage;
            _guideReturnTab = SelectedFixTab;
            SelectedGuide = ManualGuideCatalog.Get(id);
            Open(FixTab.Guides);
        }

        private void CloseGuide()
        {
            SelectedGuide = null;
            SelectedFixTab = _guideReturnTab;
            SelectedPage = _guideReturnPage;
        }

        private void OpenGuideTool(GuideTool tool)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(tool.FileName, tool.Arguments) { UseShellExecute = true })) { }
            }
            catch (Exception ex)
            {
                StatusBanner = "Không mở được cửa sổ này trên máy của bạn: " + ex.Message;
                Log("[LỖI] " + StatusBanner);
            }
        }
    }
}
