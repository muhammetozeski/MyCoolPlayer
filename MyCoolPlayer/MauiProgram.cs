using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Debug;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
#if WINDOWS
using MyCoolPlayer.Platforms.Windows;
#endif

namespace MyCoolPlayer
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            ApplicationServices.Initialize();
            if (!SingleInstanceService.TryAcquireOrForward())
            {
                Environment.Exit(0);
            }
            string wvCache = Path.Combine(AppPaths.AppCache, "WebView2");
            Directory.CreateDirectory(wvCache);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", wvCache, EnvironmentVariableTarget.Process);

            AudioEngine.Initialize();
            PlaylistService.Initialize();
            LayoutService.Initialize();
            DebugApiServer.StartIfEnabled();

            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                })
                .ConfigureLifecycleEvents(events =>
                {
#if WINDOWS
                    events.AddWindows(windows =>
                    {
                        windows.OnWindowCreated(window => WindowsHostService.Attach(window));
                    });
#endif
                });

            builder.Logging.AddProvider(new AppFileLoggerProvider());
            builder.Services.AddMauiBlazorWebView();
            builder.Services.AddBlazorWebViewDeveloperTools();

            return builder.Build();
        }

        sealed class AppFileLoggerProvider : ILoggerProvider
        {
            public ILogger CreateLogger(string categoryName) => new AppFileLogger(categoryName);
            public void Dispose() { }
        }

        sealed class AppFileLogger(string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                string msg = formatter(state, exception);
                Logger.Log($"[MAUI/{logLevel}] {category}: {msg}{(exception is null ? "" : "\n" + exception)}", isRun: true);
            }
        }
    }
}
