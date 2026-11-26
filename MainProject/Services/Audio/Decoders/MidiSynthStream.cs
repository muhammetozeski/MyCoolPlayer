using MeltySynth;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Pure C# real-time General MIDI synthesizer using MeltySynth + bundled or user-selected SoundFont (.sf2).</summary>
public sealed class MidiSynthStream : IAudioTrackStream
{
    readonly object _sync = new();
    readonly Synthesizer _synth;
    readonly MidiFileSequencer _sequencer;
    readonly MidiFile _midiFile;
    readonly string _soundFontName;
    float[] _leftBuf = new float[2048];
    float[] _rightBuf = new float[2048];
    bool _ended;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName => $"MeltySynth ({_soundFontName})";
    public TimeSpan Duration { get; }
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment => $"SoundFont: {_soundFontName}";

    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return _sequencer.Position;
            }
        }
    }

    public MidiSynthStream(string filePath)
    {
        string sfPath = ResolveSoundFont();
        _soundFontName = Path.GetFileName(sfPath);
        _synth = new Synthesizer(sfPath, AppConstants.MasterSampleRate);
        _sequencer = new MidiFileSequencer(_synth);
        _midiFile = new MidiFile(filePath);
        Duration = _midiFile.Length > TimeSpan.Zero ? _midiFile.Length : TimeSpan.FromSeconds(1);
        _sequencer.Play(_midiFile, loop: false);
    }

    public static string[] GetAvailableSoundFonts()
    {
        if (!Directory.Exists(AppPaths.SoundFontsDirectory)) return [];
        return Directory.GetFiles(AppPaths.SoundFontsDirectory, "*.sf2")
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string ResolveSoundFont()
    {
        string preferred = Settings.SelectedSoundFont.Value;
        List<string> candidates = [];
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            if (Path.IsPathRooted(preferred)) candidates.Add(preferred);
            candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, preferred));
        }

        candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, "TimGM6mb.sf2"));
        candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, "VintageDreamsWaves-v2.sf2"));
        candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, "Original-Keygen-Instruments.sf2"));

        if (Directory.Exists(AppPaths.SoundFontsDirectory))
        {
            foreach (string sf in Directory.GetFiles(AppPaths.SoundFontsDirectory, "*.sf2"))
                candidates.Add(sf);
        }

        foreach (string c in candidates)
        {
            if (File.Exists(c) && new FileInfo(c).Length > 1024)
                return c;
        }

        throw new FileNotFoundException($"No SoundFont (.sf2) found in {AppPaths.SoundFontsDirectory}.");
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_ended) return 0;
            int frames = count / 2;
            if (frames <= 0) return 0;

            if (_leftBuf.Length < frames)
            {
                _leftBuf = new float[frames];
                _rightBuf = new float[frames];
            }

            _sequencer.Render(_leftBuf.AsSpan(0, frames), _rightBuf.AsSpan(0, frames));

            for (int i = 0; i < frames; i++)
            {
                buffer[offset + i * 2] = _leftBuf[i];
                buffer[offset + i * 2 + 1] = _rightBuf[i];
            }

            if (_sequencer.EndOfSequence && _sequencer.Position >= Duration)
                _ended = true;

            return frames * 2;
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            // MeltySynth sequencer restarts from 0 and fast-forwards silently to target position
            _synth.Reset();
            _sequencer.Play(_midiFile, loop: false);
            _ended = false;
            int skipFrames = (int)(Math.Clamp(position.TotalSeconds, 0, Duration.TotalSeconds) * AppConstants.MasterSampleRate);
            const int chunk = 2048;
            if (_leftBuf.Length < chunk) { _leftBuf = new float[chunk]; _rightBuf = new float[chunk]; }
            while (skipFrames > 0)
            {
                int step = Math.Min(chunk, skipFrames);
                _sequencer.Render(_leftBuf.AsSpan(0, step), _rightBuf.AsSpan(0, step));
                skipFrames -= step;
            }
        }
    }

    public void Dispose() { }
}
