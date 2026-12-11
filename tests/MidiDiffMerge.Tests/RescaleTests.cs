using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class RescaleTests
{
    private const byte MetaMarker = 0x06;

    [Fact]
    public void Rescale_DoublesAllTicks()
    {
        var marker = MidiEvent.Meta(100, MetaMarker, [0x6D]);
        var song = new SongModel(
            1,
            480,
            [MidiItem.Tempo(1920, 500_000)],
            [new TrackModel("Lead", [N(480, 60, 240)], [marker], 1000)]);

        var scaled = song.Rescale(960);

        Assert.Equal(960, scaled.Division);
        Assert.Equal(960, scaled.TicksPerQuarter);
        var note = Assert.Single(scaled.Tracks[0].Items);
        Assert.Equal(960, note.Tick);
        Assert.Equal(480, note.Duration);
        Assert.Equal(3840, Assert.Single(scaled.Conductor).Tick);
        Assert.Equal(200, Assert.Single(scaled.Tracks[0].Others).Tick);
        Assert.Equal(2000, scaled.Tracks[0].EndTick);
    }

    [Fact]
    public void Rescale_SameValue_ReturnsSameInstance()
    {
        var song = Song(Track("Piano", N(0, 60)));

        Assert.Same(song, song.Rescale(Ppq));
    }

    [Fact]
    public void Rescale_Down_RoundsAndKeepsAdjacency()
    {
        var song = new SongModel(1, 960, [], [Track("Piano", N(1, 60, 961), N(962, 62, 958))]);

        var scaled = song.Rescale(480);

        var first = scaled.Tracks[0].Items[0];
        var second = scaled.Tracks[0].Items[1];
        Assert.Equal(first.Tick + first.Duration, second.Tick);
    }

    [Fact]
    public void Rescale_Smpte_Throws()
    {
        var song = new SongModel(1, 0xE728, [], [Track("Piano", N(0, 60))]);

        Assert.Throws<InvalidOperationException>(() => song.Rescale(Ppq));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40000)]
    public void Rescale_OutOfRange_Throws(int ticksPerQuarter)
    {
        var song = Song(Track("Piano", N(0, 60)));

        Assert.Throws<ArgumentOutOfRangeException>(() => song.Rescale(ticksPerQuarter));
    }

    [Fact]
    public void Rescale_RoundTripUpAndDown_IsIdentity()
    {
        var original = Song(
            [MidiItem.Tempo(0, 500_000), MidiItem.Tempo(777, 400_000), MidiItem.TimeSignature(960, 3, 3)],
            Track("Piano", N(0, 60, 480), N(481, 62, 239), Cc(300, 7, 90)));

        var back = original.Rescale(1440).Rescale(Ppq);

        Assert.Equal(original.Conductor, back.Conductor);
        Assert.Equal(original.Tracks[0].Items, back.Tracks[0].Items);
        Assert.Equal(original.Tracks[0].EndTick, back.Tracks[0].EndTick);
    }
}
