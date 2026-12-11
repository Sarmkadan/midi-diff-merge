namespace MidiDiffMerge.Tests;

public class TempoMapZeroTests
{
    [Fact]
    public void ToSeconds_ZeroTempoAtStart_FallsBackTo120Bpm()
    {
        var map = new TempoMap(480, [new TempoChange(0, 0)]);

        Assert.Equal(0.5, map.ToSeconds(480), 9);
    }

    [Fact]
    public void ToSeconds_ZeroTempoInMiddle_KeepsPreviousTempo()
    {
        var map = new TempoMap(480, [new TempoChange(0, 500_000), new TempoChange(480, 0), new TempoChange(960, 250_000)]);

        Assert.Equal(1.0, map.ToSeconds(960), 9);
        Assert.Equal(1.25, map.ToSeconds(1440), 9);
    }

    [Fact]
    public void Bpm_OfDefaultMap_Is120()
    {
        var map = new TempoMap(480);

        Assert.Equal(120.0, map.Tempos[0].Bpm, 9);
    }

    [Fact]
    public void Song_WithZeroTempoItem_StillRoundTripsItem()
    {
        var song = SongBuilder.Song([MidiItem.Tempo(0, 0)], SongBuilder.Track("P", SongBuilder.N(0, 60)));

        var back = SongBuilder.RoundTrip(song);

        var tempo = Assert.Single(back.Conductor, i => i.Kind == ItemKind.Tempo);
        Assert.Equal(0, tempo.Value);
    }
}
