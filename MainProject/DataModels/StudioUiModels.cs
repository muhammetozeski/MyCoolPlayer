namespace MyCoolPlayer.MainProject.DataModels;

/// <summary>Indexed track row entry paired with its source playlist index for virtualized rendering and drag-and-drop.</summary>
/// <param name="Index">Zero-based index in the active playlist.</param>
/// <param name="Track">Track item model.</param>
public readonly record struct IndexedTrack(int Index, TrackItem Track);

/// <summary>Command or track entry displayed inside the command palette.</summary>
/// <param name="Kind">Short uppercase category tag.</param>
/// <param name="Title">Primary entry title.</param>
/// <param name="Subtitle">Secondary contextual description.</param>
/// <param name="Run">Async command invoked when the entry is selected.</param>
/// <param name="Track">Optional associated track for quick queue actions.</param>
public sealed record PaletteEntry(string Kind, string Title, string Subtitle, Func<Task> Run, TrackItem? Track = null);

/// <summary>Live progress snapshot published while files, folders, or external playlists stream into the UI.</summary>
/// <param name="IsActive">Whether background streaming ingestion is currently running.</param>
/// <param name="TargetPlaylistName">Destination playlist name receiving streamed tracks.</param>
/// <param name="DiscoveredCount">Total supported audio files discovered so far.</param>
/// <param name="AddedCount">Total new tracks added so far during this streaming batch.</param>
/// <param name="SkippedDuplicateCount">Duplicate tracks skipped via O(1) path/GUID sets.</param>
/// <param name="ImportedPlaylistCount">External playlists imported during the batch.</param>
public readonly record struct StreamingIngestProgress(
    bool IsActive,
    string TargetPlaylistName,
    int DiscoveredCount,
    int AddedCount,
    int SkippedDuplicateCount,
    int ImportedPlaylistCount);

/// <summary>Live progress and cancellation state for any multi-track background operation (loudness, metadata, GUID, export, copy, scan).</summary>
/// <param name="IsActive">True while the background operation is running.</param>
/// <param name="OperationKind">Machine identifier for the operation category.</param>
/// <param name="Label">Localized short status label shown on the live header pill.</param>
/// <param name="ProcessedCount">Number of tracks or files processed so far.</param>
/// <param name="TotalCount">Total target count, or 0 when unbounded/discovering.</param>
/// <param name="UpdatedCount">Number of items modified, repaired, or exported so far.</param>
/// <param name="WasCanceled">True when stopped early by user cancellation.</param>
public readonly record struct BulkOperationProgress(
    bool IsActive,
    string OperationKind,
    string Label,
    int ProcessedCount,
    int TotalCount,
    int UpdatedCount,
    bool WasCanceled = false);
