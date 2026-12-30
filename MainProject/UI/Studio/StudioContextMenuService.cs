using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.UI.Elements.Core;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>Represents a single command, section header, or separator entry inside the central studio context menu.</summary>
public sealed class StudioMenuItem
{
    /// <summary>Visible menu item label or section title.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>Optional shortcut badge displayed on the right edge.</summary>
    public string? Shortcut { get; init; }

    /// <summary>Optional universal action identifier enabling toolbar drag-and-drop and Ctrl+Click hotkey binding.</summary>
    public string? ActionId { get; init; }

    /// <summary>Whether this entry renders a horizontal separator line.</summary>
    public bool IsSeparator { get; init; }

    /// <summary>Whether this entry starts a grouped or collapsible section header.</summary>
    public bool IsSectionTitle { get; init; }

    /// <summary>Whether this command uses destructive danger styling.</summary>
    public bool IsDanger { get; init; }

    /// <summary>Whether this command displays a checked state marker.</summary>
    public bool IsChecked { get; init; }

    /// <summary>Whether this command is currently disabled.</summary>
    public bool IsDisabled { get; init; }

    /// <summary>Asynchronous callback invoked when the user activates this menu item.</summary>
    public Func<Task>? Action { get; init; }

    /// <summary>Creates a horizontal menu separator item.</summary>
    /// <returns>A separator descriptor.</returns>
    public static StudioMenuItem Sep() => new() { IsSeparator = true };

    /// <summary>Creates a section header item grouping subsequent commands.</summary>
    /// <param name="title">Localized section heading.</param>
    /// <returns>A section title descriptor.</returns>
    public static StudioMenuItem Section(string title) => new() { IsSectionTitle = true, Label = title };

    /// <summary>Creates a synchronous command item.</summary>
    /// <param name="label">Localized command label.</param>
    /// <param name="action">Synchronous callback executed on selection.</param>
    /// <param name="shortcut">Optional shortcut hint label.</param>
    /// <param name="danger">True for destructive command styling.</param>
    /// <param name="isChecked">True to render a checkmark indicator.</param>
    /// <param name="disabled">True to disable interaction.</param>
    /// <param name="actionId">Optional universal action identifier for dragging to toolbars or hotkey binding.</param>
    /// <returns>A configured command descriptor.</returns>
    public static StudioMenuItem Cmd(
        string label,
        Action action,
        string? shortcut = null,
        bool danger = false,
        bool isChecked = false,
        bool disabled = false,
        string? actionId = null) =>
        new()
        {
            Label = label,
            Shortcut = shortcut,
            ActionId = actionId,
            IsDanger = danger,
            IsChecked = isChecked,
            IsDisabled = disabled,
            Action = () => { action(); return Task.CompletedTask; }
        };

    /// <summary>Creates an asynchronous command item.</summary>
    /// <param name="label">Localized command label.</param>
    /// <param name="action">Asynchronous callback executed on selection.</param>
    /// <param name="shortcut">Optional shortcut hint label.</param>
    /// <param name="danger">True for destructive command styling.</param>
    /// <param name="isChecked">True to render a checkmark indicator.</param>
    /// <param name="disabled">True to disable interaction.</param>
    /// <param name="actionId">Optional universal action identifier for dragging to toolbars or hotkey binding.</param>
    /// <returns>A configured asynchronous command descriptor.</returns>
    public static StudioMenuItem CmdAsync(
        string label,
        Func<Task> action,
        string? shortcut = null,
        bool danger = false,
        bool isChecked = false,
        bool disabled = false,
        string? actionId = null) =>
        new()
        {
            Label = label,
            Shortcut = shortcut,
            ActionId = actionId,
            IsDanger = danger,
            IsChecked = isChecked,
            IsDisabled = disabled,
            Action = action
        };
}

/// <summary>Active popup state rendered by <see cref="Components.StudioContextMenuHost"/>.</summary>
public sealed class StudioContextMenuState
{
    /// <summary>Viewport anchor point where the context menu opens.</summary>
    public required PopupPoint AnchorPoint { get; init; }

    /// <summary>Optional header title shown above the first menu item.</summary>
    public string? Header { get; init; }

    /// <summary>Ordered menu entries including section headers, separators, and commands.</summary>
    public List<StudioMenuItem> Items { get; init; } = [];
}

/// <summary>Central state owner for the studio-wide <see cref="CorePopup"/> context menu host.</summary>
public static class StudioContextMenuService
{
    const bool IsLogEnabled = true;

    static readonly Dictionary<string, bool> SectionStates = new(StringComparer.Ordinal);

    /// <summary>Currently open context menu state, or <see langword="null"/> when dismissed.</summary>
    public static StudioContextMenuState? Active { get; private set; }

    /// <summary>Raised whenever the active menu opens, closes, or toggles a collapsible section.</summary>
    public static event Action? StateChanged;

    /// <summary>Opens a context menu anchored at <paramref name="anchor"/> with the supplied items.</summary>
    /// <param name="anchor">Viewport coordinates for popup placement.</param>
    /// <param name="items">Ordered menu entries.</param>
    /// <param name="header">Optional header caption.</param>
    public static void Open(PopupPoint anchor, List<StudioMenuItem> items, string? header = null)
    {
        SectionStates.Clear();
        Active = new StudioContextMenuState
        {
            AnchorPoint = anchor,
            Header = header,
            Items = items
        };
        NotifyStateChanged();
    }

    /// <summary>Opens a context menu at the pointer location reported by <paramref name="args"/>.</summary>
    /// <param name="args">Pointer event arguments carrying viewport coordinates.</param>
    /// <param name="header">Optional header caption.</param>
    /// <param name="items">Ordered menu entries.</param>
    public static void Open(MouseEventArgs args, string? header, List<StudioMenuItem> items) =>
        Open(new PopupPoint(args.ClientX, args.ClientY), items, header);

    /// <summary>Closes the active context menu and notifies listeners.</summary>
    public static void Dismiss()
    {
        if (Active is null)
            return;
        Active = null;
        NotifyStateChanged();
    }

    /// <summary>Closes the active context menu only if one is currently visible.</summary>
    public static void DismissIfOpen()
    {
        if (Active is not null)
            Dismiss();
    }

    /// <summary>Returns whether a collapsible section key is currently expanded.</summary>
    /// <param name="key">Unique section key within the active menu.</param>
    /// <param name="defaultOpen">Fallback expansion state before the user toggles the section.</param>
    /// <returns><see langword="true"/> when expanded.</returns>
    public static bool IsSectionExpanded(string key, bool defaultOpen) =>
        SectionStates.TryGetValue(key, out bool open) ? open : defaultOpen;

    /// <summary>Toggles expansion state for a collapsible context menu section and refreshes the popup.</summary>
    /// <param name="key">Unique section key within the active menu.</param>
    /// <param name="defaultOpen">Fallback expansion state when toggling for the first time.</param>
    public static void ToggleSection(string key, bool defaultOpen)
    {
        SectionStates[key] = !IsSectionExpanded(key, defaultOpen);
        NotifyStateChanged();
    }

    /// <summary>Dismisses the menu and executes <paramref name="item"/> inside the shared exception boundary.</summary>
    /// <param name="item">Activated menu item.</param>
    /// <returns>Completed task once the action finishes.</returns>
    public static async Task InvokeItemAsync(StudioMenuItem item)
    {
        Dismiss();
        if (item.Action is null)
            return;

        OperationResult<bool> result = await RunSafelyAsync(async _ =>
        {
            await item.Action();
        }, operationName: $"ContextMenu:{item.Label}");

        if (!result.Succeeded && result.Status != OperationStatus.Canceled)
        {
            DialogWindowState.ReportOperationError(new OperationErrorReport(
                ErrorKey: $"ctx-menu:{item.Label}",
                Title: Strings.ErrorDialogDefaultTitle,
                UserMessage: string.Format(Strings.ErrorUiOperationFailedFormat, item.Label),
                TechnicalDetail: result.Error?.ToString(),
                RetryAction: () => InvokeItemAsync(item)));
        }
    }

    static void NotifyStateChanged()
    {
        try
        {
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log($"StudioContextMenuService.StateChanged subscriber failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }
}
