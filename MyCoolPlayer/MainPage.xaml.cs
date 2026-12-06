using System.Diagnostics;
using Microsoft.AspNetCore.Components.WebView.Maui;
using MyCoolPlayer.MainProject.UI;

namespace MyCoolPlayer;

/// <summary>Root MAUI content page hosting the single-stage transparent BlazorWebView.</summary>
public partial class MainPage : ContentPage
{
    const bool IsLogEnabled = true;

    /// <summary>Initializes the XAML tree and ensures <see cref="Routes"/> is mounted on <c>#app</c>.</summary>
    public MainPage()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            Log("MainPage constructor starting", isRun: IsLogEnabled);
            InitializeComponent();
            Log($"MainPage XAML initialized; hostPage='{blazorWebView.HostPage}'; rootComponents={blazorWebView.RootComponents.Count}", isRun: IsLogEnabled);
            if (blazorWebView.RootComponents.Count == 0)
            {
                blazorWebView.RootComponents.Add(new RootComponent
                {
                    Selector = "#app",
                    ComponentType = typeof(Routes)
                });
                Log("MainPage explicitly registered Routes on #app because XAML SourceGen left RootComponents empty.", LogLevel.Warning, isRun: IsLogEnabled);
            }
        }
        finally
        {
            stopwatch.Stop();
            Log($"MainPage constructor finished; rootComponents={blazorWebView.RootComponents.Count}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }
}
