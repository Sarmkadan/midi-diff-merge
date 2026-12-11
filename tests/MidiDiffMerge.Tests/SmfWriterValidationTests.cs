namespace MidiDiffMerge.Tests;

public class SmfWriterValidationTests
{
    private static MidiFile FileWith(params MidiEvent[] events) => new(0, 96, [new MidiTrack(events)]);

    [Fact]
    public void Write_DataByteAbove127_Throws()
    {
        var file = FileWith(MidiEvent.ControlChange(0, 0, 7, 200));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("data byte", ex.Message);
        Assert.Contains("tick 0", ex.Message);
    }

    [Fact]
    public void Write_WrongDataLength_Throws()
    {
        var file = FileWith(new MidiEvent(0, MidiEventKind.Channel, 0x90, 0, [60]));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("data byte", ex.Message);
    }

    [Theory]
    [InlineData((byte)0x7F)]
    [InlineData((byte)0xF8)]
    public void Write_ChannelStatusOutOfRange_Throws(byte status)
    {
        var file = FileWith(new MidiEvent(0, MidiEventKind.Channel, status, 0, [1, 2]));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("channel status", ex.Message);
    }

    [Fact]
    public void Write_MetaTypeAbove127_Throws()
    {
        var file = FileWith(MidiEvent.Meta(0, 0x80, []));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("meta type", ex.Message);
    }

    [Fact]
    public void Write_SysexWithWrongStatus_Throws()
    {
        var file = FileWith(new MidiEvent(0, MidiEventKind.Sysex, 0xF1, 0, []));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("sysex status", ex.Message);
    }

    [Fact]
    public void Write_DeltaBeyondVariableLengthLimit_Throws()
    {
        var file = FileWith(MidiEvent.ControlChange(0, 0, 7, 1), MidiEvent.ControlChange(0x10000000, 0, 7, 1));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("delta", ex.Message);
    }

    [Fact]
    public void Write_DeltaAboveIntMaxValue_Throws()
    {
        var file = FileWith(MidiEvent.ControlChange(0, 0, 7, 1), MidiEvent.ControlChange(3_000_000_000L, 0, 7, 1));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("delta", ex.Message);
    }

    [Fact]
    public void Write_NegativeTick_Throws()
    {
        var file = FileWith(MidiEvent.ControlChange(-1, 0, 7, 1));

        var ex = Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(file));

        Assert.Contains("negative", ex.Message);
    }

    [Fact]
    public void Write_DivisionOutOfRange_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(new MidiFile(1, 70000, [new MidiTrack()])));
        Assert.Throws<InvalidOperationException>(() => SmfWriter.ToBytes(new MidiFile(1, 0, [new MidiTrack()])));
    }

    [Fact]
    public void Write_MaxDelta_IsAccepted()
    {
        var file = FileWith(MidiEvent.ControlChange(0x0FFFFFFF, 0, 7, 1));

        var reread = SmfReader.Read(SmfWriter.ToBytes(file));

        Assert.Equal(0x0FFFFFFF, reread.Tracks.Single().Events[0].Tick);
    }
}
