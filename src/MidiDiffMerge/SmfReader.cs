using System.Buffers.Binary;

namespace MidiDiffMerge;

/// <summary>
/// Managed parser for SMF format 0/1/2 with running status, meta and sysex events.
/// Unknown chunks are skipped.
/// </summary>
public static class SmfReader
{
    /// <summary>Default upper bound, in bytes, for inputs accepted by <see cref="ReadFile(string)"/> and <see cref="Read(Stream)"/>.</summary>
    public const long DefaultMaxFileBytes = 64L * 1024 * 1024;

    private const int MinHeaderBytes = 14;
    private const int CopyChunkBytes = 81_920;

    public static MidiFile ReadFile(string path) => ReadFile(path, DefaultMaxFileBytes);

    /// <summary>
    /// Reads a file, rejecting it before its body is loaded when it is larger than <paramref name="maxBytes"/>
    /// or does not start with an MThd chunk or a RIFF container.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is smaller than 14, the minimum header size.</exception>
    /// <exception cref="MidiFormatException">The file is over the limit or is not a valid SMF header.</exception>
    public static MidiFile ReadFile(string path, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        ValidateMaxBytes(maxBytes);

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var length = fs.Length;
        if (length > maxBytes)
        {
            throw LimitExceeded(length, maxBytes);
        }

        if (length < MinHeaderBytes)
        {
            throw new MidiFormatException("Missing MThd header chunk.");
        }

        var data = new byte[length];
        fs.ReadExactly(data.AsSpan(0, 4));
        if (!data.AsSpan(0, 4).SequenceEqual("MThd"u8) && !data.AsSpan(0, 4).SequenceEqual("RIFF"u8))
        {
            throw new MidiFormatException("Missing MThd header chunk.");
        }

        fs.ReadExactly(data.AsSpan(4));
        return Read(data);
    }

    public static MidiFile Read(Stream stream) => Read(stream, DefaultMaxFileBytes);

    /// <summary>
    /// Reads SMF data from a stream, stopping as soon as more than <paramref name="maxBytes"/> have been read.
    /// The stream does not need to be seekable.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is smaller than 14, the minimum header size.</exception>
    /// <exception cref="MidiFormatException">The stream holds more than the limit or is not valid SMF.</exception>
    public static MidiFile Read(Stream stream, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ValidateMaxBytes(maxBytes);

        using var ms = new MemoryStream();
        var chunk = new byte[CopyChunkBytes];
        long total = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw LimitExceeded(total, maxBytes);
            }

            ms.Write(chunk, 0, read);
        }

        return Read(ms.GetBuffer().AsSpan(0, (int)total));
    }

    private static void ValidateMaxBytes(long maxBytes)
    {
        if (maxBytes < MinHeaderBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes), maxBytes, $"Limit must be at least {MinHeaderBytes} bytes.");
        }
    }

    private static MidiFormatException LimitExceeded(long length, long maxBytes) =>
        new(FormattableString.Invariant($"File is {length} bytes, larger than the {maxBytes} byte limit for MIDI files."));

    /// <summary>
    /// Parses SMF bytes. A RIFF container with form type RMID is unwrapped first and its "data" chunk is parsed as SMF.
    /// </summary>
    /// <exception cref="MidiFormatException">The data is not a valid SMF file or a valid RMID container.</exception>
    public static MidiFile Read(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 4 && data[..4].SequenceEqual("RIFF"u8))
        {
            data = UnwrapRmid(data);
        }

        return ReadSmf(data);
    }

    /// <summary>
    /// Returns the payload of the RMID "data" chunk. Other sub-chunks are skipped; chunk sizes are checked against the input.
    /// </summary>
    private static ReadOnlySpan<byte> UnwrapRmid(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || !data[8..12].SequenceEqual("RMID"u8))
        {
            throw new MidiFormatException("RIFF container is not an RMID file.");
        }

        var pos = 12;
        while (pos + 8 <= data.Length)
        {
            var id = data.Slice(pos, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 4)..]);
            pos += 8;
            if (size > (uint)(data.Length - pos))
            {
                throw new MidiFormatException("RIFF chunk length exceeds file size.");
            }

            if (id.SequenceEqual("data"u8))
            {
                return data.Slice(pos, (int)size);
            }

            // RIFF chunks are word-aligned: an odd-sized chunk is followed by one pad byte.
            pos += (int)size + (int)(size & 1);
        }

        throw new MidiFormatException("RMID file has no data chunk.");
    }

    private static MidiFile ReadSmf(ReadOnlySpan<byte> data)
    {
        var pos = 0;
        if (data.Length < 14 || !data[..4].SequenceEqual("MThd"u8))
        {
            throw new MidiFormatException("Missing MThd header chunk.");
        }

        long headerLength = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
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

        pos = (int)(8 + headerLength);
        var tracks = new List<MidiTrack>();
        while (pos + 8 <= data.Length && tracks.Count < trackCount)
        {
            var id = data.Slice(pos, 4);
            var length = BinaryPrimitives.ReadUInt32BigEndian(data[(pos + 4)..]);
            pos += 8;
            if (length > (uint)(data.Length - pos))
            {
                throw new MidiFormatException("Chunk length exceeds file size.");
            }

            if (id.SequenceEqual("MTrk"u8))
            {
                tracks.Add(ReadTrack(data.Slice(pos, (int)length)));
            }

            pos += (int)length;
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
        if (length < 0 || length > data.Length - pos)
        {
            throw new MidiFormatException("Event length exceeds track size.");
        }

        var result = data.Slice(pos, length).ToArray();
        pos += length;
        return result;
    }
}
