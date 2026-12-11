namespace MidiDiffMerge.Tests;

public class TempoMapTests
{
    [Fact]
    public void ToBarBeat_DefaultFourFour()
    {
        var map = new TempoMap(480);

        Assert.Equal("1:1", map.FormatPosition(0));
        Assert.Equal("1:2", map.FormatPosition(480));
        Assert.Equal("2:1", map.FormatPosition(1920));
        Assert.Equal("2:3+120", map.FormatPosition(1920 + 960 + 120));
    }

    [Fact]
    public void ToBarBeat_TimeSignatureChange_RestartsBarCounting()
    {
        // Two bars of 4/4, then 6/8 (beat = eighth = 240 ticks, bar = 1440 ticks).
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 4, 4), new TimeSignatureChange(3840, 6, 8)]);

        Assert.Equal("3:1", map.FormatPosition(3840));
        Assert.Equal("3:4", map.FormatPosition(3840 + 720));
        Assert.Equal("4:1", map.FormatPosition(3840 + 1440));
    }

    [Fact]
    public void ToSeconds_IntegratesTempoChanges()
    {
        var map = new TempoMap(480, [new TempoChange(0, 500_000), new TempoChange(960, 1_000_000)]);

        Assert.Equal(1.0, map.ToSeconds(960), 6);
        Assert.Equal(2.0, map.ToSeconds(1440), 6);
    }

    [Fact]
    public void FromItems_ReadsTempoAndTimeSignatureItems()
    {
        var map = TempoMap.FromItems(480, [MidiItem.Tempo(0, 400_000), MidiItem.TimeSignature(0, 3, 2)]);

        Assert.Equal(150, map.Tempos[0].Bpm, 6);
        Assert.Equal(3, map.TimeSignatures[0].Numerator);
        Assert.Equal("2:1", map.FormatPosition(1440));
    }

    [Fact]
    public void StartsOnBarline_ChecksChangeAgainstPreviousMeter()
    {
        var aligned = new TempoMap(480, null, [new TimeSignatureChange(0, 4, 4), new TimeSignatureChange(1920, 3, 4)]);
        var midBar = new TempoMap(480, null, [new TimeSignatureChange(0, 4, 4), new TimeSignatureChange(2400, 3, 4)]);

        Assert.True(aligned.StartsOnBarline(1));
        Assert.False(midBar.StartsOnBarline(1));
    }

    [Fact]
    public void Constructor_ZeroNumerator_IsIgnoredAndFallsBackToFourFour()
    {
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 0, 4)]);

        Assert.Equal("2:1", map.FormatPosition(1920));
        Assert.Equal(1, map.IgnoredEventCount);
    }

    [Fact]
    public void Constructor_ZeroDenominator_DoesNotThrow()
    {
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 4, 0)]);

        Assert.Equal(480, map.TicksPerBeat(0));
    }

    [Fact]
    public void Constructor_InvalidSignatureMidSong_KeepsPrevious()
    {
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 3, 4), new TimeSignatureChange(1440, 0, 4)]);

        Assert.Equal("3:1", map.FormatPosition(2880));
        Assert.Equal(1, map.IgnoredEventCount);
    }

    [Fact]
    public void FromItems_DenominatorPowerOutOfRange_IsIgnored()
    {
        var map = TempoMap.FromItems(480, [MidiItem.TimeSignature(0, 4, 31)]);

        Assert.Equal(4, map.TimeSignatures[0].Numerator);
        Assert.Equal(4, map.TimeSignatures[0].Denominator);
        Assert.Equal(1, map.IgnoredEventCount);
    }

    [Fact]
    public void Constructor_ZeroTempo_IsIgnored()
    {
        var map = new TempoMap(480, [new TempoChange(0, 0)]);

        Assert.Equal(0.5, map.ToSeconds(480), 6);
        Assert.Equal(1, map.IgnoredEventCount);
    }

    [Fact]
    public void Dump_FileWithZeroNumerator_DoesNotThrow()
    {
        var song = SongBuilder.Song([MidiItem.TimeSignature(0, 0, 2)], SongBuilder.Track("notes", SongBuilder.N(0, 60)));

        var text = ReportFormatter.Dump(song);

        Assert.Contains("1:1", text, StringComparison.Ordinal);
    }
}
