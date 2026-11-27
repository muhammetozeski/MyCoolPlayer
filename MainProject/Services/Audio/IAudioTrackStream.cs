using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Live tracker module state for Keygen/Tracker formats (.xm, .it, .s3m, .mod, .mo3, .mtm).</summary>
/// <param name="TrackerType">Decoded tracker format name.</param>
/// <param name="SongTitle">Embedded module title.</param>
/// <param name="EmbeddedComments">Embedded module comments or greetings.</param>
/// <param name="CurrentOrder">Current sequence order index.</param>
/// <param name="TotalOrders">Total order count in the module sequence.</param>
/// <param name="CurrentPattern">Active pattern number.</param>
/// <param name="CurrentRow">Current row index inside the active pattern.</param>
/// <param name="PatternRows">Total row count in the active pattern.</param>
/// <param name="ChannelCount">Channel count reported in this snapshot.</param>
/// <param name="Bpm">Current beats-per-minute tempo.</param>
/// <param name="Speed">Current ticks-per-row speed.</param>
/// <param name="ChannelCells">Formatted text cells for the current row.</param>
/// <param name="ChannelLevels">Per-channel normalized VU activity levels.</param>
/// <param name="VisibleRows">Optional window of formatted rows around the playhead.</param>
/// <param name="ChannelMuted">Optional per-channel mute flags.</param>
/// <param name="SampleNames">Optional instrument or sample name list.</param>
/// <param name="TempoFactor">Active tempo multiplier.</param>
/// <param name="PitchFactor">Active pitch multiplier.</param>
public sealed record TrackerSnapshot(
    string TrackerType,
    string SongTitle,
    string EmbeddedComments,
    int CurrentOrder,
    int TotalOrders,
    int CurrentPattern,
    int CurrentRow,
    int PatternRows,
    int ChannelCount,
    double Bpm,
    int Speed,
    string[] ChannelCells,
    float[] ChannelLevels,
    TrackerRowView[]? VisibleRows = null,
    bool[]? ChannelMuted = null,
    string[]? SampleNames = null,
    double TempoFactor = 1.0,
    double PitchFactor = 1.0);

/// <summary>One formatted row in the live scrolling tracker matrix.</summary>
/// <param name="RowNumber">Zero-based row index inside the active pattern.</param>
/// <param name="IsCurrent">True when this row is currently playing.</param>
/// <param name="Cells">Formatted channel cell strings for this row.</param>
public sealed record TrackerRowView(int RowNumber, bool IsCurrent, string[] Cells);

/// <summary>
/// Unified real-time 48 kHz stereo IEEE float audio stream interface implemented by every decoder.
/// Format-specific capabilities are exposed separately via optional interfaces under
/// <c>MyCoolPlayer.MainProject.Services.Audio.Capabilities</c>.
/// </summary>
public interface IAudioTrackStream : ISampleProvider, IDisposable
{
    /// <summary>Display name of the active audio decoder backend.</summary>
    string DecoderName { get; }

    /// <summary>Total reported playback duration, or <see cref="TimeSpan.Zero"/> when unknown.</summary>
    TimeSpan Duration { get; }

    /// <summary>Current playback position within the stream.</summary>
    TimeSpan Position { get; }

    /// <summary>True when random-access seeking via <see cref="Seek"/> is supported.</summary>
    bool CanSeek { get; }

    /// <summary>True once the stream has reached end-of-playback.</summary>
    bool IsEnded { get; }

    /// <summary>Optional embedded file comment or song message.</summary>
    string? EmbeddedComment { get; }

    /// <summary>Total number of selectable subsongs inside the container.</summary>
    int SubsongCount => 1;

    /// <summary>Zero-based index of the currently active subsong.</summary>
    int CurrentSubsong => 0;

    /// <summary>Switches playback to another subsong inside the container.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True when the subsong switch succeeded; otherwise false.</returns>
    bool SelectSubsong(int index) => false;

    /// <summary>Toggles mute state on a tracker or chip channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when the channel mute state changed; otherwise false.</returns>
    bool ToggleChannelMute(int channel) => false;

    /// <summary>Solos or unsolos a single tracker or chip channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when solo isolation changed; otherwise false.</returns>
    bool SoloChannel(int channel) => false;

    /// <summary>Inverts mute state across all channels.</summary>
    /// <returns>True when channel mutes were inverted; otherwise false.</returns>
    bool InvertChannelMutes() => false;

    /// <summary>Applies a mute predicate across all channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total channel count.</param>
    /// <returns>True when the mute mask was applied; otherwise false.</returns>
    bool SetChannelMuteMask(Func<int, int, bool> shouldMute) => false;

    /// <summary>Unmutes all channels on this stream.</summary>
    void UnmuteAllChannels() { }

    /// <summary>Seeks directly to a tracker sequence order.</summary>
    /// <param name="order">Zero-based sequence order index.</param>
    /// <returns>True when order seeking succeeded; otherwise false.</returns>
    bool SeekOrder(int order) => false;

    /// <summary>Sets the tracker tempo multiplier without altering pitch.</summary>
    /// <param name="factor">Tempo factor relative to <c>1.0</c>.</param>
    /// <returns>True when the tempo factor was applied; otherwise false.</returns>
    bool SetTrackerTempoFactor(double factor) => false;

    /// <summary>Sets the tracker pitch multiplier.</summary>
    /// <param name="factor">Pitch factor relative to <c>1.0</c>.</param>
    /// <returns>True when the pitch factor was applied; otherwise false.</returns>
    bool SetTrackerPitchFactor(double factor) => false;

    /// <summary>Seeks playback to the requested timeline position.</summary>
    /// <param name="position">Target playback timestamp.</param>
    void Seek(TimeSpan position);

    /// <summary>Returns a legacy tracker pattern snapshot when supported by this decoder.</summary>
    /// <returns>Current <see cref="TrackerSnapshot"/>, or null for non-tracker streams.</returns>
    TrackerSnapshot? GetTrackerSnapshot() => null;
}
