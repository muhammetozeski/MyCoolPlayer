#if WINDOWS
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.Platforms.Windows;
#endif

namespace MyCoolPlayer
{
    public partial class MainPage : ContentPage
    {
        public MainPage()
        {
            InitializeComponent();
#if WINDOWS
            WindowsHostService.AttachPanelWebView(LayoutService.PanelPlayer, blazorWebView);
#endif
        }
    }
}
