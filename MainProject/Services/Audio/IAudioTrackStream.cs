using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Live tracker module state for Keygen/Tracker formats (.xm, .it, .s3m, .mod, .mo3, .mtm).</summary>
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
public sealed record TrackerRowView(int RowNumber, bool IsCurrent, string[] Cells);

/// <summary>Unified real-time 48kHz stereo IEEE float audio stream interface implemented by every decoder.</summary>
public interface IAudioTrackStream : ISampleProvider, IDisposable
{
    string DecoderName { get; }
    TimeSpan Duration { get; }
    TimeSpan Position { get; }
    bool CanSeek { get; }
    bool IsEnded { get; }
    string? EmbeddedComment { get; }
    int SubsongCount => 1;
    int CurrentSubsong => 0;
    bool SelectSubsong(int index) => false;
    bool ToggleChannelMute(int channel) => false;
    bool SoloChannel(int channel) => false;
    bool InvertChannelMutes() => false;
    bool SetChannelMuteMask(Func<int, int, bool> shouldMute) => false;
    void UnmuteAllChannels() { }
    bool SeekOrder(int order) => false;
    bool SetTrackerTempoFactor(double factor) => false;
    bool SetTrackerPitchFactor(double factor) => false;
    void Seek(TimeSpan position);
    TrackerSnapshot? GetTrackerSnapshot() => null;
}
