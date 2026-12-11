using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class MergeOtherEventsTests
{
    private const long Bar5 = 4 * 4 * Ppq;
    private const long Bar9 = 8 * 4 * Ppq;

    private static readonly ThreeWayMerger _merger = new();

    [Fact]
    public void Merge_MarkersAddedOnBothSides_AreBothKeptWithoutConflict()
    {
        var b = Build("Piano");
        var o = Build("Piano", Marker(Bar5, "Verse"));
        var t = Build("Piano", Marker(Bar9, "Chorus"));

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Equal(["Verse", "Chorus"], Markers(result.Merged.Tracks.Single()));
    }

    [Fact]
    public void Merge_SameMarkerAddedOnBothSides_IsKeptOnce()
    {
        var b = Build("Piano");
        var o = Build("Piano", Marker(Bar5, "Verse"));
        var t = Build("Piano", Marker(Bar5, "Verse"));

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Equal(["Verse"], Markers(result.Merged.Tracks.Single()));
    }

    [Fact]
    public void Merge_MarkerRemovedInTheirs_IsRemoved()
    {
        var b = Build("Piano", Marker(Bar5, "Verse"));
        var o = Build("Piano", Marker(Bar5, "Verse"));
        var t = Build("Piano");

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Empty(Markers(result.Merged.Tracks.Single()));
    }

    [Fact]
    public void Merge_RenameInTheirsPlusMarkerInOurs_WritesNewName()
    {
        var b = Build("Piano");
        var o = Build("Piano", Marker(Bar5, "Verse"));
        var t = Build("Grand Piano");

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        var written = RoundTrip(result.Merged).Tracks.Single();
        Assert.Equal("Grand Piano", written.Name);
        Assert.Equal(["Verse"], Markers(written));
    }

    [Fact]
    public void Merge_BothRenameDifferently_IsConflictKeepingOurs()
    {
        var b = Build("Piano");
        var o = Build("Grand Piano");
        var t = Build("Upright Piano");

        var result = _merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("track name", conflict.Description, StringComparison.Ordinal);
        Assert.Equal("Grand Piano", RoundTrip(result.Merged).Tracks.Single().Name);
    }

    [Fact]
    public void Merge_BothRenameIdentically_NoConflict()
    {
        var b = Build("Piano");
        var o = Build("Grand Piano");
        var t = Build("Grand Piano");

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Equal("Grand Piano", RoundTrip(result.Merged).Tracks.Single().Name);
    }

    [Fact]
    public void Merge_KeySignatureChangedDifferently_IsConflict()
    {
        var b = Build("Piano", KeySignature(0, [0, 0]));
        var o = Build("Piano", KeySignature(0, [1, 0]));
        var t = Build("Piano", KeySignature(0, [2, 0]));

        var result = _merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("key signature", conflict.Description, StringComparison.Ordinal);
        Assert.Equal(new byte[] { 1, 0 }, result.Merged.Tracks.Single().Others.Single(e => e.IsMeta(0x59)).Data);
    }

    [Fact]
    public void Merge_SysexAddedInTheirsOnly_IsKept()
    {
        var b = Build("Piano");
        var o = Build("Piano");
        var sysex = MidiEvent.Sysex(Bar5, [0x7E, 0x7F, 0x09, 0x01, 0xF7]);
        var t = Build("Piano", sysex);

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Contains(sysex, result.Merged.Tracks.Single().Others);
    }

    [Fact]
    public void Merge_NameAlwaysMatchesFirstTrackNameEvent()
    {
        var scenarios = new (SongModel Base, SongModel Ours, SongModel Theirs)[]
        {
            (Build("Piano"), Build("Piano", Marker(Bar5, "Verse")), Build("Piano", Marker(Bar9, "Chorus"))),
            (Build("Piano"), Build("Piano", Marker(Bar5, "Verse")), Build("Grand Piano")),
            (Build("Piano"), Build("Grand Piano"), Build("Upright Piano")),
            (Build("Piano"), Build("Grand Piano"), Build("Grand Piano")),
            (Build("Piano"), Build("Grand Piano"), Build("Piano", Marker(Bar5, "Verse"))),
            (Build("Piano", Marker(Bar5, "Verse")), Build("Piano"), Build("Grand Piano")),
            (Build("Piano", KeySignature(0, [0, 0])), Build("Piano", KeySignature(0, [1, 0])), Build("Piano", KeySignature(0, [2, 0]))),
        };

        foreach (var (b, o, t) in scenarios)
        {
            var result = _merger.Merge(b, o, t);
            var merged = result.Merged.Tracks.Single();

            Assert.Equal(RoundTrip(result.Merged).Tracks.Single().Name, merged.Name);
        }
    }

    /// <summary>
    /// One-note track whose TrackName event (tick 0) is <paramref name="name"/>, plus the extra events.
    /// <see cref="TrackModel.Name"/> is left null so <see cref="TrackAligner"/> pairs the tracks by channel;
    /// with a name, a renamed track would be split into a deletion and an addition before the event merge runs.
    /// </summary>
    private static SongModel Build(string name, params MidiEvent[] extra)
    {
        var others = new List<MidiEvent> { MidiEvent.TrackName(0, name) };
        others.AddRange(extra);
        return SongBuilder.Song(new TrackModel(null, [N(0, 60)], others, Bar9));
    }

    private static MidiEvent Marker(long tick, string text) => MidiEvent.Meta(tick, 0x06, MidiText.Encode(text));

    private static MidiEvent KeySignature(long tick, byte[] data) => MidiEvent.Meta(tick, 0x59, data);

    private static List<string> Markers(TrackModel track) =>
        track.Others.Where(e => e.IsMeta(0x06)).Select(e => MidiText.Decode(e.Data)).ToList();
}
