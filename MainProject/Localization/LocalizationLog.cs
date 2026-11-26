namespace MyCoolPlayer.MainProject.Localization;

/// <summary>Routes localization engine logs through the shared global Logger.</summary>
internal static class LocalizationLog
{
    private const bool IsLogEnabled = true;

    internal static void App(string message)
    {
        if (IsLogEnabled && LocManager.IsLogEnabled)
            Log(message, isRun: true);
    }

    internal static void Error(string message, Exception exception)
    {
        if (IsLogEnabled && LocManager.IsLogEnabled)
            Log($"{message}{Environment.NewLine}{exception}", isRun: true);
    }
}
