using System.Buffers.Binary;
using System.Text;
using MeltySynth;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Tempo change entry mapped from SMF ticks to absolute wall-clock seconds.</summary>
/// <param name="Tick">Cumulative MIDI tick where this tempo takes effect.</param>
/// <param name="MicrosecondsPerQuarter">Microseconds per quarter note (default 500000 = 120 BPM).</param>
/// <param name="TimeSeconds">Absolute timeline timestamp in seconds.</param>
public readonly record struct SmfTempoPoint(long Tick, int MicrosecondsPerQuarter, double TimeSeconds)
{
    /// <summary>Computed beats per minute for this tempo segment.</summary>
    public double Bpm => MicrosecondsPerQuarter > 0 ? 60_000_000.0 / MicrosecondsPerQuarter : 120.0;
}

/// <summary>Time signature entry mapped from SMF meta-event <c>0xFF 0x58</c>.</summary>
/// <param name="Tick">Cumulative MIDI tick.</param>
/// <param name="TimeSeconds">Absolute timeline timestamp in seconds.</param>
/// <param name="Numerator">Beats per measure.</param>
/// <param name="Denominator">Beat unit power-of-two denominator (e.g. 4, 8).</param>
public readonly record struct SmfTimeSignaturePoint(long Tick, double TimeSeconds, int Numerator, int Denominator)
{
    /// <summary>Formatted time signature string (for example <c>4/4</c>).</summary>
    public string Label => $"{Numerator}/{Denominator}";
}

/// <summary>Parsed SMF/KAR/RMI metadata, unwrapped SMF bytes, tempo/meter maps, lyrics, and loop points.</summary>
public sealed record SmfScanResult(
    byte[] SmfBytes,
    bool WasRiffWrapped,
    int SmfFormat,
    int TrackCount,
    int TicksPerQuarter,
    string Title,
    string Artist,
    string Copyright,
    string Comments,
    string Language,
    string SynthStandard,
    string KeySignature,
    IReadOnlyList<string> TrackNames,
    IReadOnlyList<string> InstrumentNames,
    IReadOnlyDictionary<int, string> ChannelTrackNames,
    IReadOnlyList<SyncedLyricLine> SyncedLyrics,
    IReadOnlyList<TrackSectionMarker> SectionMarkers,
    IReadOnlyList<SmfTempoPoint> TempoMap,
    IReadOnlyList<SmfTimeSignaturePoint> TimeSignatures,
    MidiFileLoopType DetectedLoopType,
    int? LoopStartTick,
    TimeSpan? LoopStartTime,
    bool IsKaraoke);

/// <summary>
/// Lightweight Standard MIDI File (SMF), Karaoke (.kar), and RIFF MIDI (.rmi) metadata scanner.
/// Extracts all meta-events and SysEx headers discarded by MeltySynth and unwraps RIFF containers.
/// </summary>
public static class SmfMetaScanner
{
    const bool IsLogEnabled = true;

    static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>Scans raw .mid, .kar, or .rmi bytes and returns unwrapped SMF bytes alongside full metadata.</summary>
    /// <param name="rawBytes">Raw file bytes read from disk.</param>
    /// <returns>Complete scan result with unwrapped SMF payload and synchronized metadata.</returns>
    public static SmfScanResult Scan(byte[] rawBytes)
    {
        bool wasRiff = false;
        string riffTitle = string.Empty;
        string riffArtist = string.Empty;
        string riffCopyright = string.Empty;
        string riffComments = string.Empty;

        byte[] smf;
        try
        {
            smf = UnwrapRiffIfPresent(rawBytes, ref wasRiff, ref riffTitle, ref riffArtist, ref riffCopyright, ref riffComments);
        }
        catch (Exception riffEx)
        {
            Log($"SmfMetaScanner RIFF unwrap recovered via raw byte fallback: {riffEx.Message}", isRun: IsLogEnabled);
            smf = rawBytes;
        }

        int smfFormat = 0;
        int trackCount = 0;
        int division = 480;

        string seqTitle = string.Empty;
        string karTitle = string.Empty;
        string karArtist = string.Empty;
        string karLang = string.Empty;
        string copyright = string.Empty;
        string keySignature = string.Empty;
        string synthStandard = "GM";
        bool isKaraoke = false;

        List<string> trackNames = [];
        List<string> instrumentNames = [];
        Dictionary<int, string> channelTrackNames = [];
        List<string> extraComments = [];

        List<(long Tick, int UsPerQuarter)> rawTempos = [(0, 500_000)];
        List<(long Tick, int Num, int Den)> rawTimeSigs = [];
        List<(long Tick, string Text, bool IsNewLine, bool IsParagraph)> rawLyrics = [];
        List<(long Tick, string Label)> rawMarkers = [];

        bool hasCc111 = false;
        bool hasCc116 = false;
        bool hasCc117 = false;
        int? loopStartTick = null;

        if (smf.Length >= 14 && MatchAscii(smf, 0, "MThd"))
        {
            long rawHdrLen = BinaryPrimitives.ReadUInt32BigEndian(smf.AsSpan(4, 4));
            smfFormat = BinaryPrimitives.ReadUInt16BigEndian(smf.AsSpan(8, 2));
            trackCount = BinaryPrimitives.ReadUInt16BigEndian(smf.AsSpan(10, 2));
            int rawDiv = BinaryPrimitives.ReadUInt16BigEndian(smf.AsSpan(12, 2));
            division = (rawDiv & 0x8000) == 0 && rawDiv > 0 ? rawDiv : 480;

            int pos = (int)Math.Min(smf.Length, 8L + Math.Max(6L, rawHdrLen));
            int trackIndex = 0;

            while (pos + 8 <= smf.Length)
            {
                if (!MatchAscii(smf, pos, "MTrk"))
                {
                    long skipLen = Math.Min((long)(smf.Length - pos - 8), BinaryPrimitives.ReadUInt32BigEndian(smf.AsSpan(pos + 4, 4)));
                    pos += 8 + (int)Math.Max(0L, skipLen);
                    continue;
                }

                long trkLen = BinaryPrimitives.ReadUInt32BigEndian(smf.AsSpan(pos + 4, 4));
                int trkStart = pos + 8;
                int trkEnd = (int)Math.Min((long)smf.Length, trkStart + Math.Max(0L, trkLen));
                pos = trkEnd;

                try
                {
                    ScanTrack(
                        smf, trkStart, trkEnd, trackIndex,
                        ref seqTitle, ref karTitle, ref karArtist, ref karLang,
                        ref copyright, ref keySignature, ref synthStandard, ref isKaraoke,
                        ref hasCc111, ref hasCc116, ref hasCc117, ref loopStartTick,
                        trackNames, instrumentNames, channelTrackNames, extraComments,
                        rawTempos, rawTimeSigs, rawLyrics, rawMarkers);
                }
                catch (Exception trkEx)
                {
                    Log($"SmfMetaScanner skipped malformed MTrk #{trackIndex} at offset {trkStart}: {trkEx.Message}", isRun: IsLogEnabled);
                }

                trackIndex++;
            }
        }

        // Build sorted tempo map with exact tick-to-seconds integration
        List<SmfTempoPoint> tempoMap = BuildTempoMap(rawTempos, division);
        List<SmfTimeSignaturePoint> timeSigs = BuildTimeSignatures(rawTimeSigs, tempoMap, division);

        List<SyncedLyricLine> lyrics = new(rawLyrics.Count);
        foreach (var l in rawLyrics.OrderBy(x => x.Tick))
        {
            double sec = TickToSeconds(l.Tick, tempoMap, division);
            lyrics.Add(new SyncedLyricLine(TimeSpan.FromSeconds(sec), l.Text, l.IsNewLine, l.IsParagraph));
        }

        List<TrackSectionMarker> markers = new(rawMarkers.Count);
        foreach (var m in rawMarkers.OrderBy(x => x.Tick))
        {
            double sec = TickToSeconds(m.Tick, tempoMap, division);
            markers.Add(new TrackSectionMarker(TimeSpan.FromSeconds(sec), m.Label));
        }

        TimeSpan? loopStartTime = loopStartTick is { } lt
            ? TimeSpan.FromSeconds(TickToSeconds(lt, tempoMap, division))
            : null;

        MidiFileLoopType loopType = hasCc111
            ? MidiFileLoopType.RpgMaker
            : (hasCc116 && hasCc117 ? MidiFileLoopType.FinalFantasy : MidiFileLoopType.None);

        string finalTitle = FirstNonEmpty(karTitle, seqTitle, riffTitle);
        string finalArtist = FirstNonEmpty(karArtist, riffArtist);
        string finalCopyright = FirstNonEmpty(copyright, riffCopyright);
        string finalComments = string.Join(Environment.NewLine,
            new[] { riffComments }.Concat(extraComments).Where(s => !string.IsNullOrWhiteSpace(s)));

        return new SmfScanResult(
            SmfBytes: smf,
            WasRiffWrapped: wasRiff,
            SmfFormat: smfFormat,
            TrackCount: trackCount,
            TicksPerQuarter: division,
            Title: finalTitle,
            Artist: finalArtist,
            Copyright: finalCopyright,
            Comments: finalComments,
            Language: karLang,
            SynthStandard: synthStandard,
            KeySignature: keySignature,
            TrackNames: trackNames,
            InstrumentNames: instrumentNames,
            ChannelTrackNames: channelTrackNames,
            SyncedLyrics: lyrics,
            SectionMarkers: markers,
            TempoMap: tempoMap,
            TimeSignatures: timeSigs,
            DetectedLoopType: loopType,
            LoopStartTick: loopStartTick,
            LoopStartTime: loopStartTime,
            IsKaraoke: isKaraoke || lyrics.Count > 0);
    }

    static byte[] UnwrapRiffIfPresent(
        byte[] raw,
        ref bool wasRiff,
        ref string title,
        ref string artist,
        ref string copyright,
        ref string comments)
    {
        if (raw.Length < 20 || !MatchAscii(raw, 0, "RIFF") || !MatchAscii(raw, 8, "RMID"))
            return raw;

        byte[]? extracted = null;
        int pos = 12;
        while (pos + 8 <= raw.Length)
        {
            uint chunkLen = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(pos + 4, 4));
            int dataStart = pos + 8;
            int dataEnd = (int)Math.Min(raw.Length, dataStart + (long)chunkLen);

            if (MatchAscii(raw, pos, "data") && dataEnd > dataStart)
            {
                extracted = raw.AsSpan(dataStart, dataEnd - dataStart).ToArray();
                wasRiff = true;
            }
            else if (MatchAscii(raw, pos, "LIST") && dataStart + 4 <= dataEnd && MatchAscii(raw, dataStart, "INFO"))
            {
                int sub = dataStart + 4;
                while (sub + 8 <= dataEnd)
                {
                    uint subLen = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(sub + 4, 4));
                    int subStart = sub + 8;
                    int subEnd = (int)Math.Min(dataEnd, subStart + (long)subLen);
                    string val = DecodeMidiText(raw.AsSpan(subStart, Math.Max(0, subEnd - subStart))).TrimEnd('\0').Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        if (MatchAscii(raw, sub, "INAM")) title = val;
                        else if (MatchAscii(raw, sub, "IART")) artist = val;
                        else if (MatchAscii(raw, sub, "ICOP")) copyright = val;
                        else if (MatchAscii(raw, sub, "ICMT")) comments = val;
                    }
                    sub = subEnd + (int)(subLen & 1);
                }
            }

            pos = dataEnd + (int)(chunkLen & 1);
        }

        return extracted ?? raw;
    }

    static void ScanTrack(
        byte[] smf,
        int start,
        int end,
        int trackIndex,
        ref string seqTitle,
        ref string karTitle,
        ref string karArtist,
        ref string karLang,
        ref string copyright,
        ref string keySignature,
        ref string synthStandard,
        ref bool isKaraoke,
        ref bool hasCc111,
        ref bool hasCc116,
        ref bool hasCc117,
        ref int? loopStartTick,
        List<string> trackNames,
        List<string> instrumentNames,
        Dictionary<int, string> channelTrackNames,
        List<string> extraComments,
        List<(long Tick, int UsPerQuarter)> rawTempos,
        List<(long Tick, int Num, int Den)> rawTimeSigs,
        List<(long Tick, string Text, bool IsNewLine, bool IsParagraph)> rawLyrics,
        List<(long Tick, string Label)> rawMarkers)
    {
        int p = start;
        long tick = 0;
        byte runningStatus = 0;
        string currentTrackName = string.Empty;
        int firstChannelSeen = -1;

        while (p < end)
        {
            if (!TryReadVlq(smf, ref p, end, out int delta)) break;
            tick += delta;
            if (p >= end) break;

            byte status = smf[p];
            if ((status & 0x80) != 0)
            {
                p++;
                if (status < 0xF0) runningStatus = status;
            }
            else
            {
                status = runningStatus;
                if (status == 0) break;
            }

            if (status == 0xFF) // Meta event
            {
                if (p >= end) break;
                byte metaType = smf[p++];
                if (!TryReadVlq(smf, ref p, end, out int len)) break;
                int payloadEnd = Math.Min(end, p + len);
                ReadOnlySpan<byte> payload = smf.AsSpan(p, Math.Max(0, payloadEnd - p));
                p = payloadEnd;

                switch (metaType)
                {
                    case 0x01: // Text (also .kar karaoke standard!)
                    {
                        string text = DecodeMidiText(payload);
                        if (string.IsNullOrEmpty(text)) break;
                        if (text.StartsWith("@KMIDI", StringComparison.OrdinalIgnoreCase))
                        {
                            isKaraoke = true;
                        }
                        else if (text.StartsWith("@T", StringComparison.OrdinalIgnoreCase))
                        {
                            isKaraoke = true;
                            string val = text[2..].Trim();
                            if (string.IsNullOrWhiteSpace(karTitle)) karTitle = val;
                            else if (string.IsNullOrWhiteSpace(karArtist)) karArtist = val;
                        }
                        else if (text.StartsWith("@L", StringComparison.OrdinalIgnoreCase))
                        {
                            isKaraoke = true;
                            karLang = text[2..].Trim();
                        }
                        else if (text.StartsWith("@I", StringComparison.OrdinalIgnoreCase))
                        {
                            isKaraoke = true;
                            string info = text[2..].Trim();
                            if (!string.IsNullOrWhiteSpace(info)) extraComments.Add(info);
                        }
                        else if (text.StartsWith('@'))
                        {
                            isKaraoke = true;
                        }
                        else if (isKaraoke || tick > 0)
                        {
                            if (isKaraoke)
                                AddKaraokeLyric(rawLyrics, tick, text);
                            else if (extraComments.Count < 8)
                                extraComments.Add(text.Trim());
                        }
                        else if (extraComments.Count < 8)
                        {
                            extraComments.Add(text.Trim());
                        }
                        break;
                    }
                    case 0x02: // Copyright
                    {
                        string text = DecodeMidiText(payload).Trim();
                        if (!string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(copyright))
                            copyright = text;
                        break;
                    }
                    case 0x03: // Sequence / Track Name
                    {
                        string text = DecodeMidiText(payload).Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            if (trackIndex == 0 && string.IsNullOrWhiteSpace(seqTitle))
                                seqTitle = text;
                            currentTrackName = text;
                            trackNames.Add($"Trk {trackIndex + 1:D2}: {text}");
                        }
                        break;
                    }
                    case 0x04: // Instrument Name
                    {
                        string text = DecodeMidiText(payload).Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            if (string.IsNullOrWhiteSpace(currentTrackName))
                                currentTrackName = text;
                            instrumentNames.Add(text);
                        }
                        break;
                    }
                    case 0x05: // SMF Lyric
                    {
                        string text = DecodeMidiText(payload);
                        if (!string.IsNullOrEmpty(text))
                            AddKaraokeLyric(rawLyrics, tick, text);
                        break;
                    }
                    case 0x06: // Marker
                    case 0x07: // Cue Point
                    {
                        string label = DecodeMidiText(payload).Trim();
                        if (!string.IsNullOrWhiteSpace(label))
                        {
                            rawMarkers.Add((tick, label));
                            if (label.Equals("loopStart", StringComparison.OrdinalIgnoreCase) && loopStartTick is null)
                                loopStartTick = (int)Math.Min(int.MaxValue, tick);
                        }
                        break;
                    }
                    case 0x2F: // End of Track
                        p = end;
                        break;
                    case 0x51 when payload.Length == 3: // Set Tempo
                    {
                        int us = (payload[0] << 16) | (payload[1] << 8) | payload[2];
                        if (us > 0) rawTempos.Add((tick, us));
                        break;
                    }
                    case 0x58 when payload.Length >= 2: // Time Signature
                    {
                        int num = payload[0];
                        int den = 1 << Math.Clamp((int)payload[1], 0, 6);
                        if (num > 0) rawTimeSigs.Add((tick, num, den));
                        break;
                    }
                    case 0x59 when payload.Length >= 2: // Key Signature
                    {
                        if (string.IsNullOrWhiteSpace(keySignature))
                            keySignature = FormatKeySignature((sbyte)payload[0], payload[1] != 0);
                        break;
                    }
                }
            }
            else if (status == 0xF0 || status == 0xF7) // SysEx
            {
                if (!TryReadVlq(smf, ref p, end, out int len)) break;
                int payloadEnd = Math.Min(end, p + len);
                ReadOnlySpan<byte> payload = smf.AsSpan(p, Math.Max(0, payloadEnd - p));
                p = payloadEnd;
                DetectSynthStandard(payload, ref synthStandard);
            }
            else if (status >= 0xF1) // System Common / Real-Time (0xF1..0xFE)
            {
                int sysBytes = status switch
                {
                    0xF1 or 0xF3 => 1,
                    0xF2 => 2,
                    _ => 0
                };
                if (p + sysBytes > end) break;
                p += sysBytes;
            }
            else
            {
                int cmd = status & 0xF0;
                int ch = status & 0x0F;
                if (firstChannelSeen < 0 && cmd is 0x80 or 0x90 or 0xB0 or 0xC0)
                    firstChannelSeen = ch;

                int dataBytes = cmd is 0xC0 or 0xD0 ? 1 : 2;
                if (p + dataBytes > end) break;
                if (cmd == 0xB0)
                {
                    byte cc = smf[p];
                    if (cc == 111) hasCc111 = true;
                    else if (cc == 116) hasCc116 = true;
                    else if (cc == 117) hasCc117 = true;
                }
                p += dataBytes;
            }
        }

        if (firstChannelSeen >= 0 && !string.IsNullOrWhiteSpace(currentTrackName) && !channelTrackNames.ContainsKey(firstChannelSeen))
            channelTrackNames[firstChannelSeen] = currentTrackName;
    }

    static void AddKaraokeLyric(List<(long Tick, string Text, bool IsNewLine, bool IsParagraph)> list, long tick, string raw)
    {
        bool isParagraph = raw.StartsWith('\\');
        bool isNewLine = raw.StartsWith('/') || raw.StartsWith('\r') || raw.StartsWith('\n');
        string clean = isParagraph || raw.StartsWith('/') ? raw[1..] : raw;
        clean = clean.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        if (clean.Length == 0 && !isNewLine && !isParagraph) return;
        list.Add((tick, clean, isNewLine, isParagraph));
    }

    static void DetectSynthStandard(ReadOnlySpan<byte> sysex, ref string current)
    {
        // Roland GS Reset: 41 <dev> 42 12 40 00 7F 00 41 F7
        if (sysex.Length >= 9 && sysex[0] == 0x41 && sysex[2] == 0x42 && sysex[3] == 0x12
            && sysex[4] == 0x40 && sysex[5] == 0x00 && sysex[6] == 0x7F)
        {
            current = "Roland GS";
            return;
        }

        // Yamaha XG System On: 43 <dev> 4C 00 00 7E 00 F7
        if (sysex.Length >= 7 && sysex[0] == 0x43 && sysex[2] == 0x4C && sysex[3] == 0x00
            && sysex[4] == 0x00 && sysex[5] == 0x7E)
        {
            current = "Yamaha XG";
            return;
        }

        // GM / GM2 System On: 7E 7F 09 01/03 F7
        if (sysex.Length >= 4 && sysex[0] == 0x7E && sysex[1] == 0x7F && sysex[2] == 0x09)
        {
            if (sysex[3] == 0x03 && current == "GM") current = "GM2";
            else if (sysex[3] == 0x01 && string.IsNullOrEmpty(current)) current = "GM";
        }
    }

    static List<SmfTempoPoint> BuildTempoMap(List<(long Tick, int UsPerQuarter)> rawTempos, int division)
    {
        List<SmfTempoPoint> map = [];
        double currentSec = 0;
        long prevTick = 0;
        int prevUs = 500_000;

        foreach (var item in rawTempos.OrderBy(t => t.Tick))
        {
            if (item.Tick > prevTick)
                currentSec += (item.Tick - prevTick) * (prevUs / 1_000_000.0) / division;

            if (map.Count > 0 && map[^1].Tick == item.Tick)
                map[^1] = new SmfTempoPoint(item.Tick, item.UsPerQuarter, currentSec);
            else
                map.Add(new SmfTempoPoint(item.Tick, item.UsPerQuarter, currentSec));

            prevTick = item.Tick;
            prevUs = item.UsPerQuarter;
        }

        if (map.Count == 0)
            map.Add(new SmfTempoPoint(0, 500_000, 0.0));
        return map;
    }

    static List<SmfTimeSignaturePoint> BuildTimeSignatures(
        List<(long Tick, int Num, int Den)> rawSigs,
        List<SmfTempoPoint> tempoMap,
        int division)
    {
        List<SmfTimeSignaturePoint> list = [];
        foreach (var s in rawSigs.OrderBy(x => x.Tick))
        {
            double sec = TickToSeconds(s.Tick, tempoMap, division);
            list.Add(new SmfTimeSignaturePoint(s.Tick, sec, s.Num, s.Den));
        }
        if (list.Count == 0)
            list.Add(new SmfTimeSignaturePoint(0, 0.0, 4, 4));
        return list;
    }

    static double TickToSeconds(long tick, List<SmfTempoPoint> tempoMap, int division)
    {
        SmfTempoPoint active = tempoMap[0];
        for (int i = 1; i < tempoMap.Count; i++)
        {
            if (tempoMap[i].Tick <= tick) active = tempoMap[i];
            else break;
        }
        return active.TimeSeconds + Math.Max(0, tick - active.Tick) * (active.MicrosecondsPerQuarter / 1_000_000.0) / division;
    }

    static bool TryReadVlq(byte[] data, ref int pos, int end, out int value)
    {
        value = 0;
        for (int i = 0; i < 4; i++)
        {
            if (pos >= end) return false;
            byte b = data[pos++];
            value = (value << 7) | (b & 0x7F);
            if ((b & 0x80) == 0) return true;
        }
        return true;
    }

    static bool MatchAscii(byte[] data, int offset, string tag)
    {
        if (offset + tag.Length > data.Length) return false;
        for (int i = 0; i < tag.Length; i++)
            if (data[offset + i] != (byte)tag[i]) return false;
        return true;
    }

    static string DecodeMidiText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return string.Empty;
        string utf8 = Encoding.UTF8.GetString(bytes);
        return utf8.Contains('\uFFFD') ? Latin1.GetString(bytes) : utf8;
    }

    static string FormatKeySignature(sbyte sharpsFlats, bool isMinor)
    {
        int idx = Math.Clamp(sharpsFlats + 7, 0, 14);
        string[] majors = ["Cb", "Gb", "Db", "Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#"];
        string[] minors = ["Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#", "G#", "D#", "A#"];
        return isMinor ? $"{minors[idx]} Minor" : $"{majors[idx]} Major";
    }

    static string FirstNonEmpty(params string[] values)
    {
        foreach (string v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return string.Empty;
    }
}
