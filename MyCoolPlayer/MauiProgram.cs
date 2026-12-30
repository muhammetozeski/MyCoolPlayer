using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Debug;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MsLogLevel = Microsoft.Extensions.Logging.LogLevel;
#if WINDOWS
using MyCoolPlayer.Platforms.Windows;
#endif

namespace MyCoolPlayer;

/// <summary>Bootstraps the single-stage MAUI Blazor desktop host, process-wide crash diagnostics, and core studio services.</summary>
public static class MauiProgram
{
    const bool IsLogEnabled = true;

    static int _domainAndTaskDiagnosticsHooked;
#if WINDOWS
    static int _winUiDiagnosticsHooked;
#endif

    /// <summary>Creates and configures the <see cref="MauiApp"/> host instance.</summary>
    /// <returns>Built <see cref="MauiApp"/> ready to run.</returns>
    public static MauiApp CreateMauiApp()
    {
        Stopwatch startupStopwatch = Stopwatch.StartNew();
        EnsureProcessDiagnosticsRegistered();

        try
        {
            string[] cliArgs = Environment.GetCommandLineArgs();
            Log($"MauiProgram.CreateMauiApp starting; processId={Environment.ProcessId}; argCount={cliArgs.Length}", isRun: IsLogEnabled);

#if WINDOWS
            if (cliArgs.Any(static a => string.Equals(a, "--register-shell", StringComparison.OrdinalIgnoreCase)))
            {
                bool registered = WindowsShellIntegrationService.Register();
                Log($"CLI --register-shell completed; succeeded={registered}", isRun: IsLogEnabled);
                Environment.Exit(registered ? 0 : 1);
            }

            if (cliArgs.Any(static a => string.Equals(a, "--unregister-shell", StringComparison.OrdinalIgnoreCase)))
            {
                bool unregistered = WindowsShellIntegrationService.Unregister();
                Log($"CLI --unregister-shell completed; succeeded={unregistered}", isRun: IsLogEnabled);
                Environment.Exit(unregistered ? 0 : 1);
            }
#endif

            if (!SingleInstanceService.TryAcquireOrForward())
            {
                Log("Secondary instance detected; forwarded launch arguments to primary instance and exiting.", isRun: IsLogEnabled);
                Environment.Exit(0);
            }

            var initResult = ApplicationServices.Initialize();
            if (!initResult.Succeeded)
            {
                ExceptionBoundary.LogSafely(
                    $"ApplicationServices.Initialize failed during startup; status={initResult.Status}; error={initResult.Error}",
                    isRun: IsLogEnabled);
                throw new InvalidOperationException(initResult.Error?.Message ?? "Application initialization failed.", initResult.Error);
            }

            string wvCache = Path.Combine(AppPaths.AppCache, "WebView2");
            Directory.CreateDirectory(wvCache);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", wvCache, EnvironmentVariableTarget.Process);
            Log($"Configured WebView2 portable user data folder; path='{wvCache}'", isRun: IsLogEnabled);

#if WINDOWS
            WindowsShellIntegrationService.RefreshRegistrationIfActive();
            WindowsHostService.RegisterBlazorWebViewTransparency();
#endif

            Stopwatch servicesStopwatch = Stopwatch.StartNew();
            try
            {
                AudioEngine.Initialize();
                PlaylistService.Initialize();
                LayoutService.Initialize();
                DebugApiServer.StartIfEnabled();
            }
            finally
            {
                servicesStopwatch.Stop();
                Log($"Core studio subsystems initialized; playlists={PlaylistService.Playlists.Count}; elapsedMs={servicesStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }

            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureLifecycleEvents(events =>
                {
#if WINDOWS
                    events.AddWindows(windows =>
                    {
                        windows.OnWindowCreated(static window =>
                        {
                            EnsureWinUiUnhandledExceptionRegistered();
                            WindowsHostService.Attach(window);
                        });
                    });
#endif
                });

            builder.Logging.AddProvider(new AppFileLoggerProvider());
            builder.Services.AddMauiBlazorWebView();
#if DEBUG
            builder.Services.AddBlazorWebViewDeveloperTools();
#endif

            MauiApp app = builder.Build();
            return app;
        }
        finally
        {
            startupStopwatch.Stop();
            Log($"MauiProgram.CreateMauiApp finished; elapsedMs={startupStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Idempotently wires AppDomain, TaskScheduler, and platform WinUI unhandled exception sinks to <see cref="ExceptionBoundary.LogSafely"/>.</summary>
    internal static void EnsureProcessDiagnosticsRegistered()
    {
        if (Interlocked.Exchange(ref _domainAndTaskDiagnosticsHooked, 1) == 0)
        {
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            Log("Registered process-wide AppDomain.UnhandledException and TaskScheduler.UnobservedTaskException handlers.", isRun: IsLogEnabled);
        }

#if WINDOWS
        EnsureWinUiUnhandledExceptionRegistered();
#endif
    }

#if WINDOWS
    /// <summary>Idempotently attaches to <c>Microsoft.UI.Xaml.Application.Current.UnhandledException</c> once the WinUI application singleton is live.</summary>
    internal static void EnsureWinUiUnhandledExceptionRegistered()
    {
        if (Microsoft.UI.Xaml.Application.Current is not { } winUiApp)
            return;

        if (Interlocked.Exchange(ref _winUiDiagnosticsHooked, 1) != 0)
            return;

        winUiApp.UnhandledException += OnWinUiUnhandledException;
        Log("Registered WinUI Microsoft.UI.Xaml.Application.Current.UnhandledException crash handler.", isRun: IsLogEnabled);
    }

    static void OnWinUiUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        RecordCrashDiagnostic(
            $"[CRASH/WinUI] UnhandledException; handled={e.Handled}; message={e.Message}; error={e.Exception}",
            isTerminating: !e.Handled);
    }
#endif

    static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        RecordCrashDiagnostic(
            $"[CRASH/AppDomain] UnhandledException; isTerminating={e.IsTerminating}; exceptionType={e.ExceptionObject?.GetType().FullName ?? "null"}; error={e.ExceptionObject}",
            isTerminating: e.IsTerminating);
    }

    static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        RecordCrashDiagnostic(
            $"[CRASH/TaskScheduler] UnobservedTaskException; observed={e.Observed}; innerCount={e.Exception.InnerExceptions.Count}; error={e.Exception}",
            isTerminating: false);
        e.SetObserved();
    }

    static void RecordCrashDiagnostic(string message, bool isTerminating)
    {
        bool wasLoggingActive = Logger.ActivateLogging;
        if (!wasLoggingActive)
            Logger.ActivateLogging = true;

        try
        {
            ExceptionBoundary.LogSafely(message, isRun: IsLogEnabled);
        }
        finally
        {
            if (!wasLoggingActive && !isTerminating)
                Logger.ActivateLogging = false;
        }
    }

    sealed class AppFileLoggerProvider : ILoggerProvider
    {
        const bool IsLogEnabled = true;

        public ILogger CreateLogger(string categoryName) => new AppFileLogger(categoryName);

        public void Dispose() => Log("AppFileLoggerProvider disposed.", isRun: IsLogEnabled);
    }

    sealed class AppFileLogger(string category) : ILogger
    {
        const bool IsLogEnabled = true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(MsLogLevel logLevel) => logLevel >= MsLogLevel.Warning;

        void ILogger.Log<TState>(MsLogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            string msg = formatter(state, exception);
            Log($"[MAUI/{logLevel}] category={category}; eventId={eventId.Id}; message={msg}{(exception is null ? string.Empty : $"; error={exception}")}", isRun: IsLogEnabled);
        }
    }
}
