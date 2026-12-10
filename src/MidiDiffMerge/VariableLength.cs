namespace MidiDiffMerge;

/// <summary>
/// SMF variable-length quantity encoding (7 bits per byte, MSB = continuation, at most 4 bytes).
/// </summary>
public static class VariableLength
{
    public const int MaxValue = 0x0FFFFFFF;

    public static void Write(Stream stream, int value)
    {
        if (value is < 0 or > MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Variable-length values must be within 0..0x0FFFFFFF.");
        }

        Span<byte> buffer = stackalloc byte[4];
        var count = 0;
        buffer[count++] = (byte)(value & 0x7F);
        value >>= 7;
        while (value > 0)
        {
            buffer[count++] = (byte)((value & 0x7F) | 0x80);
            value >>= 7;
        }

        for (var i = count - 1; i >= 0; i--)
        {
            stream.WriteByte(buffer[i]);
        }
    }

    public static int Read(ReadOnlySpan<byte> data, ref int position)
    {
        var value = 0;
        for (var i = 0; i < 4; i++)
        {
            if (position >= data.Length)
            {
                throw new MidiFormatException("Unexpected end of track while reading a variable-length value.");
            }

            var b = data[position++];
            value = (value << 7) | (b & 0x7F);
            if ((b & 0x80) == 0)
            {
                return value;
            }
        }

        throw new MidiFormatException("Variable-length value is longer than 4 bytes.");
    }
}
