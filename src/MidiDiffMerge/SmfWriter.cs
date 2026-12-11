using System.Buffers.Binary;

namespace MidiDiffMerge;

/// <summary>
/// Serialises a <see cref="MidiFile"/> to SMF bytes. Events must be in tick order within each track.
/// A missing end-of-track event is appended at the last tick.
/// </summary>
public static class SmfWriter
{
    public static byte[] ToBytes(MidiFile file, bool useRunningStatus = true)
    {
        using var ms = new MemoryStream();
        Write(file, ms, useRunningStatus);
        return ms.ToArray();
    }

    public static void WriteFile(MidiFile file, string path, bool useRunningStatus = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var bytes = ToBytes(file, useRunningStatus);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tempPath = Path.Combine(directory, $"{Path.GetFileName(fullPath)}.{suffix}.tmp");
        var moved = false;
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            moved = true;
        }
        finally
        {
            if (!moved)
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Keep the original exception; the temporary file is left behind.
                }
                catch (UnauthorizedAccessException)
                {
                    // Keep the original exception; the temporary file is left behind.
                }
            }
        }
    }

    public static void Write(MidiFile file, Stream stream, bool useRunningStatus = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(stream);
        if (file.Format == 0 && file.Tracks.Count != 1)
        {
            throw new InvalidOperationException("SMF format 0 requires exactly one track.");
        }

        if (file.Tracks.Count > 0xFFFF)
        {
            throw new InvalidOperationException($"SMF allows at most 65535 tracks, but the file has {file.Tracks.Count}.");
        }

        if (file.Division is < 1 or > 0xFFFF)
        {
            throw new InvalidOperationException($"Division {file.Division} is outside 1..65535.");
        }

        Span<byte> header = stackalloc byte[14];
        "MThd"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], 6);
        BinaryPrimitives.WriteUInt16BigEndian(header[8..], (ushort)file.Format);
        BinaryPrimitives.WriteUInt16BigEndian(header[10..], (ushort)file.Tracks.Count);
        BinaryPrimitives.WriteUInt16BigEndian(header[12..], (ushort)file.Division);
        stream.Write(header);

        Span<byte> chunk = stackalloc byte[8];
        for (var trackIndex = 0; trackIndex < file.Tracks.Count; trackIndex++)
        {
            var body = EncodeTrack(file.Tracks[trackIndex], trackIndex, useRunningStatus);
            "MTrk"u8.CopyTo(chunk);
            BinaryPrimitives.WriteUInt32BigEndian(chunk[4..], (uint)body.Length);
            stream.Write(chunk);
            stream.Write(body);
        }
    }

    private static byte[] EncodeTrack(MidiTrack track, int trackIndex, bool useRunningStatus)
    {
        using var ms = new MemoryStream();
        long previous = 0;
        var running = 0;
        var ended = false;
        foreach (var ev in track.Events)
        {
            if (ended)
            {
                throw new InvalidOperationException("Events found after end-of-track.");
            }

            if (ev.Tick < 0)
            {
                throw new InvalidOperationException($"Track {trackIndex}, tick {ev.Tick}: tick must not be negative.");
            }

            if (ev.Tick < previous)
            {
                throw new InvalidOperationException($"Track events are not in tick order ({ev.Tick} after {previous}).");
            }

            var delta = ev.Tick - previous;
            if (delta > VariableLength.MaxValue)
            {
                throw new InvalidOperationException(
                    $"Track {trackIndex}, tick {ev.Tick}: delta {delta} exceeds the variable-length limit {VariableLength.MaxValue}.");
            }

            VariableLength.Write(ms, (int)delta);
            previous = ev.Tick;
            switch (ev.Kind)
            {
                case MidiEventKind.Channel:
                    if (ev.Status is < 0x80 or > 0xEF)
                    {
                        throw new InvalidOperationException(
                            $"Track {trackIndex}, tick {ev.Tick}: channel status 0x{ev.Status:X2} is outside 0x80..0xEF.");
                    }

                    if (ev.Data.Length != MidiEvent.DataLength(ev.Status))
                    {
                        throw new InvalidOperationException(
                            $"Track {trackIndex}, tick {ev.Tick}: channel status 0x{ev.Status:X2} needs {MidiEvent.DataLength(ev.Status)} data byte(s), found {ev.Data.Length}.");
                    }

                    foreach (var b in ev.Data)
                    {
                        if (b > 0x7F)
                        {
                            throw new InvalidOperationException(
                                $"Track {trackIndex}, tick {ev.Tick}: data byte 0x{b:X2} exceeds 0x7F.");
                        }
                    }

                    if (!useRunningStatus || ev.Status != running)
                    {
                        ms.WriteByte(ev.Status);
                    }

                    running = ev.Status;
                    ms.Write(ev.Data);
                    break;
                case MidiEventKind.Meta:
                    if (ev.MetaType > 0x7F)
                    {
                        throw new InvalidOperationException(
                            $"Track {trackIndex}, tick {ev.Tick}: meta type 0x{ev.MetaType:X2} exceeds 0x7F.");
                    }

                    ms.WriteByte(0xFF);
                    ms.WriteByte(ev.MetaType);
                    VariableLength.Write(ms, ev.Data.Length);
                    ms.Write(ev.Data);
                    running = 0;
                    ended = ev.MetaType == MidiEvent.MetaEndOfTrack;
                    break;
                case MidiEventKind.Sysex:
                    if (ev.Status is not (0xF0 or 0xF7))
                    {
                        throw new InvalidOperationException(
                            $"Track {trackIndex}, tick {ev.Tick}: sysex status 0x{ev.Status:X2} must be 0xF0 or 0xF7.");
                    }

                    ms.WriteByte(ev.Status);
                    VariableLength.Write(ms, ev.Data.Length);
                    ms.Write(ev.Data);
                    running = 0;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown event kind {ev.Kind}.");
            }
        }

        if (!ended)
        {
            ms.Write([0x00, 0xFF, MidiEvent.MetaEndOfTrack, 0x00]);
        }

        return ms.ToArray();
    }
}
