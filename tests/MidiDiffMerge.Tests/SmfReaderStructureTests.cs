namespace MidiDiffMerge.Tests;

public class SmfReaderStructureTests
{
    private static byte[] Smf(int format, int tracks, int division, params byte[][] trackChunks)
    {
        List<byte> bytes =
        [
            0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6,
            (byte)(format >> 8), (byte)format,
            (byte)(tracks >> 8), (byte)tracks,
            (byte)(division >> 8), (byte)division,
        ];
        foreach (var body in trackChunks)
        {
            var length = (uint)body.Length;
            bytes.AddRange([0x4D, 0x54, 0x72, 0x6B, (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length]);
            bytes.AddRange(body);
        }

        return bytes.ToArray();
    }

    [Fact]
    public void Read_HeaderLongerThanSix_SkipsExtraHeaderBytes()
    {
        byte[] bytes =
        [
            0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 8,
            0, 0, 0, 1, 0, 96,
            0xAA, 0xBB,
            0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 4,
            0x00, 0xFF, 0x2F, 0x00,
        ];

        var file = SmfReader.Read(bytes);

        Assert.Equal(96, file.Division);
        var track = Assert.Single(file.Tracks);
        Assert.Single(track.Events);
        Assert.True(track.Events[0].IsMeta(MidiEvent.MetaEndOfTrack));
    }

    [Fact]
    public void Read_Format2_IsAccepted()
    {
        var file = SmfReader.Read(Smf(2, 1, 96, [0x00, 0xFF, 0x2F, 0x00]));

        Assert.Equal(2, file.Format);
    }

    [Fact]
    public void Read_Format3_ThrowsWithMessageContainingUnsupported()
    {
        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(Smf(3, 1, 96, [0x00, 0xFF, 0x2F, 0x00])));

        Assert.Contains("Unsupported", ex.Message);
    }

    [Fact]
    public void Read_DivisionZero_Throws()
    {
        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(Smf(0, 1, 0, [0x00, 0xFF, 0x2F, 0x00])));

        Assert.Contains("Division must not be zero", ex.Message);
    }

    [Fact]
    public void Read_MoreMtrkChunksThanDeclared_IgnoresExtras()
    {
        var file = SmfReader.Read(Smf(0, 1, 96, [0x00, 0xFF, 0x2F, 0x00], [0x00, 0x90, 0x3C, 0x40, 0x00, 0xFF, 0x2F, 0x00]));

        Assert.Single(file.Tracks);
    }

    [Fact]
    public void Read_FewerMtrkThanDeclared_Throws()
    {
        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(Smf(0, 2, 96, [0x00, 0xFF, 0x2F, 0x00])));

        Assert.Contains("Header declares 2 tracks but 1 were found", ex.Message);
    }

    [Fact]
    public void Read_TrackWithoutEndOfTrack_IsAccepted()
    {
        var file = SmfReader.Read(Smf(0, 1, 96, [0x00, 0x90, 0x3C, 0x64, 0x60, 0x80, 0x3C, 0x40]));

        var events = file.Tracks.Single().Events;
        Assert.Equal(2, events.Count);
        Assert.True(events[0].IsNoteOn);
        Assert.True(events[1].IsNoteOff);
        Assert.DoesNotContain(events, e => e.IsMeta(MidiEvent.MetaEndOfTrack));
    }

    [Fact]
    public void Read_EndOfTrackStopsParsing_TrailingBytesIgnored()
    {
        // The trailing 0xF1 would be rejected as a system message if it were parsed.
        var file = SmfReader.Read(Smf(0, 1, 96, [0x00, 0x90, 0x3C, 0x64, 0x60, 0xFF, 0x2F, 0x00, 0x00, 0xF1, 0x00]));

        var events = file.Tracks.Single().Events;
        Assert.Equal(2, events.Count);
        Assert.True(events[1].IsMeta(MidiEvent.MetaEndOfTrack));
    }

    [Fact]
    public void Read_MetaClearsRunningStatus_BareDataByteThrows()
    {
        var ex = Assert.Throws<MidiFormatException>(() =>
            SmfReader.Read(Smf(0, 1, 96, [0x00, 0x90, 0x3C, 0x64, 0x00, 0xFF, 0x01, 0x00, 0x00, 0x3C, 0x40])));

        Assert.Contains("without running status", ex.Message);
    }

    [Fact]
    public void Read_SysexClearsRunningStatus_BareDataByteThrows()
    {
        var ex = Assert.Throws<MidiFormatException>(() =>
            SmfReader.Read(Smf(0, 1, 96, [0x00, 0x90, 0x3C, 0x64, 0x00, 0xF0, 0x01, 0x7E, 0x00, 0x3C, 0x40])));

        Assert.Contains("without running status", ex.Message);
    }

    [Theory]
    [InlineData(0xF8)]
    [InlineData(0xF1)]
    public void Read_SystemRealtimeByteInTrack_Throws(int status)
    {
        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(Smf(0, 1, 96, [0x00, (byte)status, 0x00, 0xFF, 0x2F, 0x00])));

        Assert.Contains("not valid in an SMF track", ex.Message);
    }

    [Fact]
    public void Read_ChannelDataByteAbove7F_Throws()
    {
        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(Smf(0, 1, 96, [0x00, 0x90, 0x3C, 0x90, 0x00, 0xFF, 0x2F, 0x00])));

        Assert.Contains("out of range", ex.Message);
    }

    [Fact]
    public void Read_ProgramChangeAndChannelPressure_TakeOneDataByte()
    {
        var file = SmfReader.Read(Smf(0, 1, 96, [0x00, 0xC0, 0x05, 0x00, 0xD0, 0x40, 0x00, 0xFF, 0x2F, 0x00]));

        var events = file.Tracks.Single().Events;
        Assert.Equal(3, events.Count);
        Assert.Equal(new byte[] { 0x05 }, events[0].Data);
        Assert.Equal(new byte[] { 0x40 }, events[1].Data);
    }

    [Fact]
    public void Read_SysexContinuationF7_KeepsStatusF7()
    {
        var file = SmfReader.Read(Smf(0, 1, 96, [0x00, 0xF7, 0x02, 0xAA, 0xBB, 0x00, 0xFF, 0x2F, 0x00]));

        var sysex = file.Tracks.Single().Events[0];
        Assert.Equal(MidiEventKind.Sysex, sysex.Kind);
        Assert.Equal(0xF7, sysex.Status);
        Assert.Equal(new byte[] { 0xAA, 0xBB }, sysex.Data);
    }

    [Fact]
    public void Read_StreamOverload_EqualsSpanOverload()
    {
        var bytes = Smf(0, 1, 96, [0x00, 0x90, 0x3C, 0x64, 0x60, 0x80, 0x3C, 0x40, 0x00, 0xFF, 0x2F, 0x00]);

        var fromStream = SmfReader.Read(new MemoryStream(bytes)).Tracks.Single().Events;
        var fromSpan = SmfReader.Read(bytes.AsSpan()).Tracks.Single().Events;

        Assert.Equal(fromSpan.Count, fromStream.Count);
        Assert.All(fromSpan.Zip(fromStream), p => Assert.True(p.First.ContentEquals(p.Second)));
    }
}
