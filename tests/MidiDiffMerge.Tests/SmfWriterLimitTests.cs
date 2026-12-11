using System.Buffers.Binary;

namespace MidiDiffMerge.Tests;

public class SmfWriterLimitTests
{
    [Fact]
    public void Write_MoreThan65535Tracks_Throws()
    {
        var file = new MidiFile(1, 480, Enumerable.Range(0, 65536).Select(_ => new MidiTrack()));

        Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));
    }

    [Fact]
    public void Write_Exactly65535Tracks_Succeeds_AndReadsBack()
    {
        var file = new MidiFile(1, 480, Enumerable.Range(0, 65535).Select(_ => new MidiTrack()));

        var bytes = SmfWriter.ToBytes(file);

        Assert.Equal(65535, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(10)));
        Assert.Equal(65535, SmfReader.Read(bytes).Tracks.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Write_DivisionOutOfRange_Throws(int division)
    {
        var file = new MidiFile(1, division, [new MidiTrack()]);

        Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));
    }

    [Fact]
    public void Write_FailureWritesNothing()
    {
        var file = new MidiFile(1, 480, Enumerable.Range(0, 65536).Select(_ => new MidiTrack()));
        using var target = new MemoryStream();

        Assert.Throws<InvalidOperationException>(() => SmfWriter.Write(file, target));

        Assert.Equal(0, target.Length);
    }
}
