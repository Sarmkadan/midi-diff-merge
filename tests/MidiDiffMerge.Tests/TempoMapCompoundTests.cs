namespace MidiDiffMerge.Tests;

public class TempoMapCompoundTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-480)]
    public void Ctor_NonPositiveDivision_Throws(int ticksPerQuarter)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TempoMap(ticksPerQuarter));
    }

    [Fact]
    public void Normalise_LastChangeAtSameTickWins()
    {
        var map = new TempoMap(480, [new TempoChange(0, 400_000), new TempoChange(0, 600_000)]);

        Assert.Equal(600_000, map.Tempos.Single().MicrosecondsPerQuarter);
    }

    [Fact]
    public void Normalise_FirstChangeAfterZero_GetsDefaultInserted()
    {
        // Default 500000 µs/quarter at ppq 480 is 0.5 s per 480 ticks, so 960 ticks is 1.0 s.
        var map = new TempoMap(480, [new TempoChange(960, 600_000)]);

        Assert.Equal(2, map.Tempos.Count);
        Assert.Equal(0, map.Tempos[0].Tick);
        Assert.Equal(500_000, map.Tempos[0].MicrosecondsPerQuarter);
        Assert.Equal(1.0, map.ToSeconds(960), 6);
    }

    [Fact]
    public void ToBarBeat_SixEight()
    {
        // ppq 480: beat (eighth) = 480 * 4 / 8 = 240 ticks, bar = 6 * 240 = 1440 ticks.
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 6, 8)]);

        Assert.Equal(new BarBeat(2, 1, 0), map.ToBarBeat(1440));
        Assert.Equal(new BarBeat(2, 2, 0), map.ToBarBeat(1680));
        Assert.Equal(new BarBeat(2, 1, 60), map.ToBarBeat(1500));
    }

    [Fact]
    public void ToBarBeat_ThreeFour_LastBeatBoundary()
    {
        // ppq 480 in 3/4: beat = 480 ticks, bar = 1440 ticks.
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 3, 4)]);

        Assert.Equal(new BarBeat(1, 3, 479), map.ToBarBeat(1439));
        Assert.Equal(new BarBeat(2, 1, 0), map.ToBarBeat(1440));
    }

    [Fact]
    public void ToBarBeat_SignatureChangeMidBar_StartsNewBar()
    {
        // 4/4 at 0 has 1920-tick bars. Tick 2400 is 1.25 bars in, so the partial bar counts as a full one.
        var map = new TempoMap(480, null, [new TimeSignatureChange(0, 4, 4), new TimeSignatureChange(2400, 3, 4)]);

        Assert.Equal(new BarBeat(3, 1, 0), map.ToBarBeat(2400));
    }

    [Fact]
    public void ToSeconds_BeforeFirstTempoChangeAndNegativeTick_IsZero()
    {
        var map = new TempoMap(480, [new TempoChange(960, 600_000)]);

        Assert.Equal(0.0, map.ToSeconds(0), 6);
        Assert.Equal(0.0, map.ToSeconds(-480), 6);
    }

    [Theory]
    [InlineData(480, "1 beat")]
    [InlineData(240, "0.5 beats")]
    [InlineData(1440, "3 beats")]
    [InlineData(160, "0.333 beats")]
    [InlineData(0, "0 beats")]
    public void FormatLength_Theory(long duration, string expected)
    {
        var map = new TempoMap(480);

        Assert.Equal(expected, map.FormatLength(0, duration));
    }

    [Fact]
    public void BarBeat_ToString_WithAndWithoutRemainder()
    {
        Assert.Equal("3:2", new BarBeat(3, 2, 0).ToString());
        Assert.Equal("3:2+15", new BarBeat(3, 2, 15).ToString());
    }

    [Fact]
    public void Bpm_ofTempoChange()
    {
        // 60,000,000 µs per minute / 500,000 µs per quarter = 120 quarters per minute.
        Assert.Equal(120.0, new TempoChange(0, 500_000).Bpm, 6);
    }
}
