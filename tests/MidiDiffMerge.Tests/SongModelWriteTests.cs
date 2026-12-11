using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class SongModelWriteTests
{
    private static List<MidiEvent> AtTick(MidiTrack track, long tick) =>
        track.Events.Where(e => e.Tick == tick).ToList();

    // Song without conductor events, so track 0 holds only the events under test.
    private static SongModel NoConductor(params TrackModel[] tracks) => Song([], tracks);

    [Fact]
    public void ToFile_SameTick_OrdersNoteOffBeforeNoteOn()
    {
        var song = NoConductor(new TrackModel(null, [N(0, 60, 480), N(480, 60, 480)], [], 960));

        var events = AtTick(song.ToFile(1).Tracks[0], 480);

        Assert.Equal(2, events.Count);
        Assert.True(events[0].IsNoteOff);
        Assert.True(events[1].IsNoteOn);
    }

    [Fact]
    public void ToFile_SameTick_ProgramChangeThenCcThenNote()
    {
        var items = new[]
        {
            N(0, 60, 480),
            Cc(0, 7, 100),
            new MidiItem(ItemKind.ProgramChange, 0, 0, 5, 0),
        };
        var song = NoConductor(new TrackModel(null, items, [], 480));

        var events = AtTick(song.ToFile(1).Tracks[0], 0);

        Assert.Equal(3, events.Count);
        Assert.Equal(0xC0, events[0].Command);
        Assert.Equal(0xB0, events[1].Command);
        Assert.True(events[2].IsNoteOn);
    }

    [Fact]
    public void ToFile_SameTickMetaBeforeSysexBeforeChannel()
    {
        var others = new[]
        {
            MidiEvent.Sysex(0, [0x7E, 0x09, 0xF7]),
            MidiEvent.Meta(0, 0x01, [0x68, 0x69]),
        };
        var song = NoConductor(new TrackModel(null, [N(0, 60, 480)], others, 480));

        var events = AtTick(song.ToFile(1).Tracks[0], 0);

        Assert.Equal(3, events.Count);
        Assert.True(events[0].IsMeta(0x01));
        Assert.Equal(MidiEventKind.Sysex, events[1].Kind);
        Assert.True(events[2].IsNoteOn);
    }

    [Fact]
    public void ToFile_ConductorEventsLandInFirstTrackOnly()
    {
        var song = Song(Track("A", N(0, 60)), Track("B", N(0, 62)));

        var file = song.ToFile(1);

        Assert.Equal(2, file.Tracks.Count);
        Assert.Contains(file.Tracks[0].Events, e => e.IsMeta(MidiEvent.MetaTempo));
        Assert.DoesNotContain(file.Tracks[1].Events, e => e.IsMeta(MidiEvent.MetaTempo));
        Assert.DoesNotContain(file.Tracks[1].Events, e => e.IsMeta(MidiEvent.MetaTimeSignature));
    }

    [Fact]
    public void ToFile_EndOfTrackIsLastAndUsesEndTickWhenLater()
    {
        var song = NoConductor(new TrackModel(null, [N(480, 60, 480)], [], 4000));

        var events = song.ToFile(1).Tracks[0].Events;

        Assert.True(events[^1].IsMeta(MidiEvent.MetaEndOfTrack));
        Assert.Equal(4000, events[^1].Tick);
        Assert.Equal(960, events[^2].Tick);
    }

    [Fact]
    public void ToFile_EndOfTrackUsesLastEventWhenEndTickIsSmaller()
    {
        var song = NoConductor(new TrackModel(null, [N(480, 60, 480)], [], 100));

        var events = song.ToFile(1).Tracks[0].Events;

        Assert.True(events[^1].IsMeta(MidiEvent.MetaEndOfTrack));
        Assert.Equal(960, events[^1].Tick);
    }

    [Fact]
    public void ToFile_EmptySong_HasOneTrackWithOnlyEndOfTrack()
    {
        var file = new SongModel(1, Ppq, [], []).ToFile(1);

        var track = Assert.Single(file.Tracks);
        var ev = Assert.Single(track.Events);
        Assert.True(ev.IsMeta(MidiEvent.MetaEndOfTrack));
        Assert.Equal(0, ev.Tick);
    }

    [Fact]
    public void ToFile_FormatZero_ContainsExactlyOneTrackWithAllEvents()
    {
        var song = Song(Track("A", N(0, 60), N(480, 62)), Track("B", N(0, 64, 480, 100, 1)));

        var file = song.ToFile(0);

        Assert.Equal(0, file.Format);
        var track = Assert.Single(file.Tracks);
        Assert.Equal(3, track.Events.Count(e => e.IsNoteOn));
    }

    [Fact]
    public void ToFile_FormatOverrideOneToTwo_KeepsTrackCountAndWritesFormat2()
    {
        var song = Song(Track("A", N(0, 60)), Track("B", N(0, 62)));

        var file = song.ToFile(2);

        Assert.Equal(2, file.Format);
        Assert.Equal(2, file.Tracks.Count);
    }

    [Fact]
    public void ToFile_TrackNameStaysAFirstEvent()
    {
        var track = new TrackModel(
            "Piano",
            [new MidiItem(ItemKind.ProgramChange, 0, 0, 5, 0)],
            [MidiEvent.TrackName(0, "Piano")],
            0);

        // The track has no notes, so its end-of-track also lands on tick 0; it is not part of this check.
        var events = AtTick(NoConductor(track).ToFile(1).Tracks[0], 0)
            .Where(e => !e.IsMeta(MidiEvent.MetaEndOfTrack))
            .ToList();

        Assert.Equal(2, events.Count);
        Assert.True(events[0].IsMeta(MidiEvent.MetaTrackName));
        Assert.Equal(0xC0, events[1].Command);
    }
}
