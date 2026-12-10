using System.Buffers.Binary;

namespace MidiDiffMerge;

/// <summary>
/// Managed parser for SMF format 0/1/2 with running status, meta and sysex events.
/// Unknown chunks are skipped.
/// </summary>
public static class SmfReader
{
    public static MidiFile ReadFile(string path) => Read(File.ReadAllBytes(path));

    public static MidiFile Read(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Read(ms.ToArray());
    }

    public static MidiFile Read(ReadOnlySpan<byte> data)
    {
        var pos = 0;
        if (data.Length < 14 || !data[..4].SequenceEqual("MThd"u8))
        {
            throw new MidiFormatException("Missing MThd header chunk.");
        }

        var headerLength = (int)BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
        if (headerLength < 6 || 8 + headerLength > data.Length)
        {
            throw new MidiFormatException("Invalid MThd chunk length.");
        }

        int format = BinaryPrimitives.ReadUInt16BigEndian(data[8..]);
        int trackCount = BinaryPrimitives.ReadUInt16BigEndian(data[10..]);
        int division = BinaryPrimitives.ReadUInt16BigEndian(data[12..]);
        if (format > 2)
        {
            throw new MidiFormatException($"Unsupported SMF format {format}.");
        }

        if (division == 0)
        {
            throw new MidiFormatException("Division must not be zero.");
        }

        pos = 8 + headerLength;
        var tracks = new List<MidiTrack>();
        while (pos + 8 <= data.Length && tracks.Count < trackCount)
        {
            var id = data.Slice(pos, 4);
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 4)..]);
            pos += 8;
            if (length < 0 || pos + length > data.Length)
            {
                throw new MidiFormatException("Chunk length exceeds file size.");
            }

            if (id.SequenceEqual("MTrk"u8))
            {
                tracks.Add(ReadTrack(data.Slice(pos, length)));
            }

            pos += length;
        }

        if (tracks.Count != trackCount)
        {
            throw new MidiFormatException($"Header declares {trackCount} tracks but {tracks.Count} were found.");
        }

        return new MidiFile(format, division, tracks);
    }

    private static MidiTrack ReadTrack(ReadOnlySpan<byte> data)
    {
        var events = new List<MidiEvent>();
        var pos = 0;
        long tick = 0;
        var runningStatus = 0;
        while (pos < data.Length)
        {
            tick += VariableLength.Read(data, ref pos);
            if (pos >= data.Length)
            {
                throw new MidiFormatException("Unexpected end of track after delta time.");
            }

            int status = data[pos];
            if (status == 0xFF)
            {
                pos++;
                var type = Next(data, ref pos);
                var len = VariableLength.Read(data, ref pos);
                var payload = Take(data, ref pos, len);
                runningStatus = 0;
                var meta = MidiEvent.Meta(tick, type, payload);
                events.Add(meta);
                if (type == MidiEvent.MetaEndOfTrack)
                {
                    break;
                }
            }
            else if (status is 0xF0 or 0xF7)
            {
                pos++;
                var len = VariableLength.Read(data, ref pos);
                events.Add(MidiEvent.Sysex(tick, Take(data, ref pos, len), status == 0xF7));
                runningStatus = 0;
            }
            else
            {
                if (status < 0x80)
                {
                    if (runningStatus == 0)
                    {
                        throw new MidiFormatException($"Data byte 0x{status:X2} without running status at tick {tick}.");
                    }

                    status = runningStatus;
                }
                else
                {
                    if (status >= 0xF0)
                    {
                        throw new MidiFormatException($"System message 0x{status:X2} is not valid in an SMF track.");
                    }

                    pos++;
                    runningStatus = status;
                }

                var payload = Take(data, ref pos, MidiEvent.DataLength(status));
                foreach (var b in payload)
                {
                    if (b > 0x7F)
                    {
                        throw new MidiFormatException($"Channel data byte 0x{b:X2} out of range at tick {tick}.");
                    }
                }

                events.Add(new MidiEvent(tick, MidiEventKind.Channel, (byte)status, 0, payload));
            }
        }

        return new MidiTrack(events);
    }

    private static byte Next(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos >= data.Length)
        {
            throw new MidiFormatException("Unexpected end of track.");
        }

        return data[pos++];
    }

    private static byte[] Take(ReadOnlySpan<byte> data, ref int pos, int length)
    {
        if (length < 0 || pos + length > data.Length)
        {
            throw new MidiFormatException("Event length exceeds track size.");
        }

        var result = data.Slice(pos, length).ToArray();
        pos += length;
        return result;
    }
}
