namespace MidiDiffMerge.Tests;

public class ZeroLengthNoteTests
{
    [Fact]
    public void RoundTrip_ZeroLengthNote_KeepsZeroDuration()
    {
        var song = SongBuilder.Song(SongBuilder.Track("Drums", SongBuilder.N(0, 36, 0), SongBuilder.N(480, 38)));

        var reread = SongBuilder.RoundTrip(song);

        Assert.Equal(song.Tracks[0].Items, reread.Tracks[0].Items);
    }

    [Fact]
    public void ToFile_ZeroLengthNote_WritesOnBeforeOff()
    {
        var song = SongBuilder.Song(SongBuilder.Track("Drums", SongBuilder.N(0, 36, 0)));

        var events = song.ToFile().Tracks[0].Events.ToList();
        var on = events.FindIndex(e => e.Tick == 0 && e.IsNoteOn && e.Data[0] == 36);
        var off = events.FindIndex(e => e.Tick == 0 && e.IsNoteOff && e.Data[0] == 36);

        Assert.True(on >= 0);
        Assert.True(off >= 0);
        Assert.True(on < off);
    }

    [Fact]
    public void ToFile_BackToBackSamePitch_StillWritesOffBeforeOn()
    {
        var song = SongBuilder.Song(SongBuilder.Track("Lead", SongBuilder.N(0, 60, 480), SongBuilder.N(480, 60, 480)));

        var events = song.ToFile().Tracks[0].Events.ToList();
        var off = events.FindIndex(e => e.Tick == 480 && e.IsNoteOff && e.Data[0] == 60);
        var on = events.FindIndex(e => e.Tick == 480 && e.IsNoteOn && e.Data[0] == 60);

        Assert.True(off >= 0);
        Assert.True(on >= 0);
        Assert.True(off < on);

        var reread = SongBuilder.RoundTrip(song);
        Assert.Equal(song.Tracks[0].Items, reread.Tracks[0].Items);
    }

    [Fact]
    public void RoundTrip_ZeroLengthNoteAtEndOfPreviousSamePitchNote()
    {
        var song = SongBuilder.Song(SongBuilder.Track("Lead", SongBuilder.N(0, 60, 480), SongBuilder.N(480, 60, 0)));

        var reread = SongBuilder.RoundTrip(song);

        Assert.Equal(song.Tracks[0].Items, reread.Tracks[0].Items);
    }

    [Fact]
    public void RoundTrip_Format0_ZeroLengthNote()
    {
        var track = SongBuilder.Track("Drums", SongBuilder.N(0, 36, 0), SongBuilder.N(96, 38));
        var song = new SongModel(0, 96, [MidiItem.Tempo(0, 500_000)], [track]);

        var reread = SongBuilder.RoundTrip(song);

        Assert.Equal(0, reread.Format);
        var notes = reread.Tracks.SelectMany(t => t.Items).Where(i => i.Kind == ItemKind.Note).ToList();
        Assert.Equal(track.Items, notes);
    }
}
