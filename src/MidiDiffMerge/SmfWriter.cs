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

    public static void WriteFile(MidiFile file, string path, bool useRunningStatus = true) =>
        File.WriteAllBytes(path, ToBytes(file, useRunningStatus));

    public static void Write(MidiFile file, Stream stream, bool useRunningStatus = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(stream);
        if (file.Format == 0 && file.Tracks.Count != 1)
        {
            throw new InvalidOperationException("SMF format 0 requires exactly one track.");
        }

        Span<byte> header = stackalloc byte[14];
        "MThd"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], 6);
        BinaryPrimitives.WriteUInt16BigEndian(header[8..], (ushort)file.Format);
        BinaryPrimitives.WriteUInt16BigEndian(header[10..], (ushort)file.Tracks.Count);
        BinaryPrimitives.WriteUInt16BigEndian(header[12..], (ushort)file.Division);
        stream.Write(header);

        Span<byte> chunk = stackalloc byte[8];
        foreach (var track in file.Tracks)
        {
            var body = EncodeTrack(track, useRunningStatus);
            "MTrk"u8.CopyTo(chunk);
            BinaryPrimitives.WriteUInt32BigEndian(chunk[4..], (uint)body.Length);
            stream.Write(chunk);
            stream.Write(body);
        }
    }

    private static byte[] EncodeTrack(MidiTrack track, bool useRunningStatus)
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

            if (ev.Tick < previous)
            {
                throw new InvalidOperationException($"Track events are not in tick order ({ev.Tick} after {previous}).");
            }

            VariableLength.Write(ms, checked((int)(ev.Tick - previous)));
            previous = ev.Tick;
            switch (ev.Kind)
            {
                case MidiEventKind.Channel:
                    if (!useRunningStatus || ev.Status != running)
                    {
                        ms.WriteByte(ev.Status);
                    }

                    running = ev.Status;
                    ms.Write(ev.Data);
                    break;
                case MidiEventKind.Meta:
                    ms.WriteByte(0xFF);
                    ms.WriteByte(ev.MetaType);
                    VariableLength.Write(ms, ev.Data.Length);
                    ms.Write(ev.Data);
                    running = 0;
                    ended = ev.MetaType == MidiEvent.MetaEndOfTrack;
                    break;
                case MidiEventKind.Sysex:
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
