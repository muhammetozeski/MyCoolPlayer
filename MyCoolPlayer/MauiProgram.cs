using Microsoft.Extensions.Logging;
using MsLogLevel = Microsoft.Extensions.Logging.LogLevel;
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
        const bool IsLogEnabled = true;

        public static MauiApp CreateMauiApp()
        {
            if (!SingleInstanceService.TryAcquireOrForward())
            {
                Environment.Exit(0);
            }

            AppDomain.CurrentDomain.UnhandledException += static (_, e) =>
                Log($"UnhandledException: {e.ExceptionObject}", isRun: IsLogEnabled);
            TaskScheduler.UnobservedTaskException += static (_, e) =>
                Log($"UnobservedTaskException: {e.Exception}", isRun: IsLogEnabled);

            var initResult = ApplicationServices.Initialize();
            if (!initResult.Succeeded)
            {
                Log($"ApplicationServices.Initialize başarısız: {initResult.Error?.Message}", isRun: IsLogEnabled);
                throw new InvalidOperationException(initResult.Error?.Message ?? "Application initialization failed.");
            }
            string wvCache = Path.Combine(AppPaths.AppCache, "WebView2");
            Directory.CreateDirectory(wvCache);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", wvCache, EnvironmentVariableTarget.Process);
#if WINDOWS
            WindowsHostService.RegisterBlazorWebViewTransparency();
#endif

            AudioEngine.Initialize();
            PlaylistService.Initialize();
            LayoutService.Initialize();
            DebugApiServer.StartIfEnabled();

            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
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
#if DEBUG
            builder.Services.AddBlazorWebViewDeveloperTools();
#endif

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
            public bool IsEnabled(MsLogLevel logLevel) => logLevel >= MsLogLevel.Warning;

            public void Log<TState>(MsLogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                string msg = formatter(state, exception);
                LogMauiWarning($"[MAUI/{logLevel}] {category}: {msg}{(exception is null ? "" : "\n" + exception)}");
            }
        }

        static void LogMauiWarning(string message) => Log(message, isRun: IsLogEnabled);
    }
}
