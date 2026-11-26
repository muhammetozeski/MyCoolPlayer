using Microsoft.AspNetCore.Components.WebView.Maui;
using MyCoolPlayer.MainProject.UI;
#if WINDOWS
using MyCoolPlayer.Platforms.Windows;
#endif

namespace MyCoolPlayer;

/// <summary>Hosts an independent frameless MyCoolPlayer desktop window (playlists, tracks, tracker, eq, or settings).</summary>
public sealed class PanelPopOutPage : ContentPage
{
    public PanelPopOutPage(string panelId)
    {
        BackgroundColor = Colors.Transparent;
        var wv = new BlazorWebView
        {
            HostPage = "wwwroot/index.html",
            StartPath = $"/panel/{panelId}"
        };
        wv.RootComponents.Add(new RootComponent
        {
            Selector = "#app",
            ComponentType = typeof(Routes)
        });
#if WINDOWS
        WindowsHostService.AttachPanelWebView(panelId, wv);
#endif
        Content = wv;
    }
}
