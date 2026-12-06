using Microsoft.AspNetCore.Components.WebView.Maui;
using MyCoolPlayer.MainProject.UI;

namespace MyCoolPlayer;

/// <summary>Root MAUI content page hosting the single-stage transparent BlazorWebView.</summary>
public partial class MainPage : ContentPage
{
    const bool IsLogEnabled = false;

    /// <summary>Initializes the XAML tree and ensures <see cref="Routes"/> is mounted on <c>#app</c>.</summary>
    public MainPage()
    {
        InitializeComponent();
        Log($"MainPage initialized; hostPage='{blazorWebView.HostPage}'; rootComponents={blazorWebView.RootComponents.Count}", isRun: IsLogEnabled);
        if (blazorWebView.RootComponents.Count == 0)
        {
            blazorWebView.RootComponents.Add(new RootComponent
            {
                Selector = "#app",
                ComponentType = typeof(Routes)
            });
            Log("MainPage explicitly registered Routes on #app because XAML SourceGen left RootComponents empty.", isRun: true);
        }
    }
}
