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
