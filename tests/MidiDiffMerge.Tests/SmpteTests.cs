namespace MidiDiffMerge.Tests;

public class SmpteTests
{
    // Division word: high byte is the negated frame rate (-25 = 0xE7), low byte is ticks per frame (40).
    private const int Fps25Tpf40 = 0xE728;

    // -29 is 29.97 drop-frame.
    private const int DropFrame2997Tpf40 = 0xE328;

    private static SongModel WriteAndRead(int division, long endTick)
    {
        var file = new MidiFile(1, division, [new MidiTrack([MidiEvent.EndOfTrack(endTick)])]);
        return SongModel.FromFile(SmfReader.Read(SmfWriter.ToBytes(file)));
    }

    [Fact]
    public void Smpte25Fps40Tpf_ReadBack_UsesAbsoluteTimecodeAndSeconds()
    {
        var song = WriteAndRead(Fps25Tpf40, 0);

        Assert.Equal(0, song.TicksPerQuarter);
        Assert.Equal(new SmpteTiming(25, false, 40), song.Smpte);
        Assert.NotNull(song.TempoMap.Smpte);
    }

    [Theory]
    [InlineData(0L, "00:00:00:00", 0.0)]
    [InlineData(40L, "00:00:00:01", 0.04)]
    [InlineData(1025L, "00:00:01:00+25", 1.025)]
    [InlineData(62120L, "00:01:02:03", 62.12)]
    [InlineData(3_600_000L, "01:00:00:00", 3600.0)]
    public void Smpte25Fps40Tpf_PositionsAndSeconds(long tick, string position, double seconds)
    {
        var map = WriteAndRead(Fps25Tpf40, tick).TempoMap;

        Assert.Equal(position, map.FormatPosition(tick));
        Assert.Equal(seconds, map.ToSeconds(tick), 9);
    }

    [Theory]
    [InlineData(0L, "00:00:00:00")]
    [InlineData(1799L, "00:00:59:29")]
    [InlineData(1800L, "00:01:00:02")]
    [InlineData(17982L, "00:10:00:00")]
    [InlineData(107892L, "01:00:00:00")]
    public void Smpte2997DropFrame_LabelsSkipFramesAndSecondsUseRealRate(long frames, string position)
    {
        const int tpf = 40;
        var map = WriteAndRead(DropFrame2997Tpf40, frames * tpf).TempoMap;

        Assert.Equal(position, map.FormatPosition(frames * tpf));
        Assert.Equal(frames * 1001.0 / 30000.0, map.ToSeconds(frames * tpf), 9);
    }

    [Fact]
    public void Smpte2997DropFrame_OffsetInsideFrameIsAppended()
    {
        var map = WriteAndRead(DropFrame2997Tpf40, 1800 * 40 + 7).TempoMap;

        Assert.Equal("00:01:00:02+7", map.FormatPosition(1800 * 40 + 7));
    }

    [Fact]
    public void Smpte_FormatLength_ReportsSeconds()
    {
        var map = WriteAndRead(Fps25Tpf40, 0).TempoMap;

        Assert.Equal("0.04 s", map.FormatLength(0, 40));
    }

    [Fact]
    public void Smpte_BarBeatPositions_AreRejected()
    {
        var map = WriteAndRead(Fps25Tpf40, 0).TempoMap;

        Assert.Throws<InvalidOperationException>(() => map.ToBarBeat(40));
    }

    [Fact]
    public void Smpte_UnsupportedFrameRate_IsRejected()
    {
        // -27 fps does not exist in SMF.
        Assert.Throws<MidiFormatException>(() => SmpteTiming.FromDivision(0xE528));
    }

    [Fact]
    public void FromDivision_TicksPerQuarterNoteDivision_ReturnsNull()
    {
        Assert.Null(SmpteTiming.FromDivision(480));
    }
}
