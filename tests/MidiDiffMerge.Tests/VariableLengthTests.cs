namespace MidiDiffMerge.Tests;

public class VariableLengthTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(0x7F, 1)]
    [InlineData(0x80, 2)]
    [InlineData(0x3FFF, 2)]
    [InlineData(0x4000, 3)]
    [InlineData(0x1FFFFF, 3)]
    [InlineData(0x200000, 4)]
    [InlineData(VariableLength.MaxValue, 4)]
    public void Write_EveryBoundary_RoundTrips(int value, int expectedByteCount)
    {
        using var ms = new MemoryStream();
        VariableLength.Write(ms, value);
        var data = ms.ToArray();

        Assert.Equal(expectedByteCount, data.Length);

        var position = 0;
        var decoded = VariableLength.Read(data, ref position);

        Assert.Equal(value, decoded);
        Assert.Equal(expectedByteCount, position);
    }

    [Fact]
    public void Write_RandomValues_RoundTrip()
    {
        var rng = new Random(12345);
        var values = new int[5000];
        for (var i = 0; i < values.Length; i++)
        {
            // Log-uniform spread: shift a random int right by 0..27 bits so small magnitudes are common.
            values[i] = (rng.Next() >> rng.Next(0, 28)) & VariableLength.MaxValue;
        }

        using var ms = new MemoryStream();
        foreach (var value in values)
        {
            VariableLength.Write(ms, value);
        }

        var data = ms.ToArray();
        var position = 0;
        foreach (var expected in values)
        {
            Assert.Equal(expected, VariableLength.Read(data, ref position));
        }

        Assert.Equal(data.Length, position);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(VariableLength.MaxValue + 1)]
    [InlineData(int.MaxValue)]
    public void Write_NegativeOrTooLarge_Throws(int value)
    {
        using var ms = new MemoryStream();

        Assert.Throws<ArgumentOutOfRangeException>(() => VariableLength.Write(ms, value));
        Assert.Equal(0, ms.Length);
    }

    [Fact]
    public void Read_FiveByteEncoding_ThrowsMidiFormatException()
    {
        byte[] data = [0x80, 0x80, 0x80, 0x80, 0x00];
        var position = 0;

        var ex = Assert.Throws<MidiFormatException>(() => VariableLength.Read(data, ref position));
        Assert.Equal("Variable-length value is longer than 4 bytes.", ex.Message);
    }

    [Fact]
    public void Read_Truncated_ThrowsAtEveryPrefix()
    {
        using var ms = new MemoryStream();
        VariableLength.Write(ms, VariableLength.MaxValue);
        var encoded = ms.ToArray();
        Assert.Equal(4, encoded.Length);

        for (var length = 0; length < encoded.Length; length++)
        {
            var prefix = encoded[..length];
            var position = 0;

            var ex = Assert.Throws<MidiFormatException>(() => VariableLength.Read(prefix, ref position));
            Assert.Equal("Unexpected end of track while reading a variable-length value.", ex.Message);
        }
    }

    [Fact]
    public void Read_NonCanonicalLeadingZeroBytes_AreAccepted()
    {
        // Leniency: redundant leading 0x80 continuation bytes are decoded rather than rejected,
        // so 80 80 05 reads as 5 and consumes all three bytes.
        byte[] data = [0x80, 0x80, 0x05];
        var position = 0;

        Assert.Equal(5, VariableLength.Read(data, ref position));
        Assert.Equal(3, position);
    }

    [Fact]
    public void Read_StopsAtFirstTerminatingByte_LeavesRest()
    {
        byte[] data = [0x81, 0x00, 0xFF];
        var position = 0;

        Assert.Equal(128, VariableLength.Read(data, ref position));
        Assert.Equal(2, position);
        Assert.Equal((byte)0xFF, data[position]);
    }

    [Fact]
    public void Read_StartPositionBeyondEnd_Throws()
    {
        byte[] data = [0x00];
        var position = data.Length;

        var ex = Assert.Throws<MidiFormatException>(() => VariableLength.Read(data, ref position));
        Assert.Equal("Unexpected end of track while reading a variable-length value.", ex.Message);
    }
}
