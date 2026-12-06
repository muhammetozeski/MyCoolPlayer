using System.Diagnostics;
using MyCoolPlayer.MainProject.Infrastructure;

namespace MyCoolPlayer;

/// <summary>Root MAUI application managing top-level window creation and crash-boundary verification.</summary>
public partial class App : Application
{
    const bool IsLogEnabled = true;

    /// <summary>Initializes XAML resources and ensures process/WinUI crash handlers are active.</summary>
    public App()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            MauiProgram.EnsureProcessDiagnosticsRegistered();
            Log("App constructor starting", isRun: IsLogEnabled);
            InitializeComponent();
        }
        catch (Exception ex)
        {
            ExceptionBoundary.LogSafely($"[CRASH/App] App constructor failed; error={ex}", isRun: IsLogEnabled);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            Log($"App constructor finished; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Creates the primary host window mounting <see cref="MainPage"/> and wires lifecycle transition logs.</summary>
    /// <param name="activationState">Platform activation context, if provided.</param>
    /// <returns>Configured primary MAUI <see cref="Window"/>.</returns>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            MauiProgram.EnsureProcessDiagnosticsRegistered();
            Log($"App.CreateWindow starting; hasActivationState={activationState is not null}", isRun: IsLogEnabled);

            var window = new Window(new MainPage()) { Title = "MyCoolPlayer" };
            window.Created += static (_, _) => Log("Primary MAUI window lifecycle: Created", isRun: IsLogEnabled);
            window.Activated += static (_, _) => Log("Primary MAUI window lifecycle: Activated", isRun: IsLogEnabled);
            window.Deactivated += static (_, _) => Log("Primary MAUI window lifecycle: Deactivated", isRun: IsLogEnabled);
            window.Stopped += static (_, _) => Log("Primary MAUI window lifecycle: Stopped", isRun: IsLogEnabled);
            window.Destroying += static (_, _) => Log("Primary MAUI window lifecycle: Destroying", isRun: IsLogEnabled);
            return window;
        }
        catch (Exception ex)
        {
            ExceptionBoundary.LogSafely($"[CRASH/App] App.CreateWindow failed; error={ex}", isRun: IsLogEnabled);
            throw;
        }
        finally
        {
            stopwatch.Stop();
            Log($"App.CreateWindow finished; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }
}
