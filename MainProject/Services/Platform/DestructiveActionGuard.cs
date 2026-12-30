using MyCoolPlayer.MainProject.Services.Layout;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>
/// Single central confirmation gateway required before executing any delete, remove, clear, subtract, deduplicate, or reset operation anywhere in the application.
/// </summary>
public static class DestructiveActionGuard
{
    const bool IsLogEnabled = true;

    /// <summary>
    /// Prompts the user for explicit confirmation via <see cref="DialogWindowState.ConfirmDestructiveAsync"/> and runs <paramref name="action"/> only when confirmed.
    /// </summary>
    /// <param name="title">Localized confirmation heading describing the destructive operation.</param>
    /// <param name="message">Localized body explaining exactly what will be removed, cleared, or reset.</param>
    /// <param name="action">Asynchronous destructive action executed only after user confirmation.</param>
    /// <param name="confirmLabel">Optional localized label for the destructive confirm button.</param>
    /// <returns><see langword="true"/> if the user confirmed and the action executed; otherwise <see langword="false"/>.</returns>
    public static async Task<bool> RunConfirmedAsync(
        string title,
        string message,
        Func<Task> action,
        string? confirmLabel = null)
    {
        ArgumentNullException.ThrowIfNull(action);

        bool confirmed = await DialogWindowState.ConfirmDestructiveAsync(title, message, confirmLabel);
        if (!confirmed)
        {
            Log($"Destructive action canceled by user; title='{title}'", isRun: IsLogEnabled);
            return false;
        }

        Log($"Destructive action confirmed by user; executing '{title}'", isRun: IsLogEnabled);
        var result = await RunSafelyAsync(async _ =>
        {
            await action();
        }, operationName: $"ConfirmedDestructive:{title}");

        if (!result.Succeeded && result.Status != OperationStatus.Canceled)
        {
            DialogWindowState.ReportOperationError(new OperationErrorReport(
                ErrorKey: $"destructive:{title}",
                Title: Strings.ErrorDialogDefaultTitle,
                UserMessage: string.Format(Strings.ErrorUiOperationFailedFormat, title),
                TechnicalDetail: result.Error?.ToString()));
            return false;
        }

        return true;
    }

    /// <summary>
    /// Prompts the user for explicit confirmation via <see cref="DialogWindowState.ConfirmDestructiveAsync"/> and runs synchronous <paramref name="action"/> only when confirmed.
    /// </summary>
    /// <param name="title">Localized confirmation heading describing the destructive operation.</param>
    /// <param name="message">Localized body explaining exactly what will be removed, cleared, or reset.</param>
    /// <param name="action">Synchronous destructive action executed only after user confirmation.</param>
    /// <param name="confirmLabel">Optional localized label for the destructive confirm button.</param>
    /// <returns><see langword="true"/> if the user confirmed and the action executed; otherwise <see langword="false"/>.</returns>
    public static Task<bool> RunConfirmedAsync(
        string title,
        string message,
        Action action,
        string? confirmLabel = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RunConfirmedAsync(
            title,
            message,
            () =>
            {
                action();
                return Task.CompletedTask;
            },
            confirmLabel);
    }

    /// <summary>
    /// Fire-and-forget convenience wrapper for UI button callbacks that must pass through the central destructive confirmation gateway.
    /// </summary>
    /// <param name="title">Localized confirmation heading describing the destructive operation.</param>
    /// <param name="message">Localized body explaining what will be deleted, removed, or reset.</param>
    /// <param name="action">Synchronous destructive action executed only after confirmation.</param>
    /// <param name="confirmLabel">Optional localized label for the destructive confirm button.</param>
    public static void RequestConfirmed(
        string title,
        string message,
        Action action,
        string? confirmLabel = null)
    {
        _ = RunConfirmedAsync(title, message, action, confirmLabel);
    }
}
