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
}
