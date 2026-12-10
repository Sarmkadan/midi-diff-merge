using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class ThreeWayMergerTests
{
    private static readonly ThreeWayMerger _merger = new();

    [Fact]
    public void Merge_NonOverlappingEdits_CombinesBothSides()
    {
        var b = Song(Track("Piano", N(0, 60), N(480, 62), N(960, 64)));
        var o = Song(Track("Piano", N(0, 60, velocity: 70), N(480, 62), N(960, 64), N(1440, 65)));
        var t = Song(Track("Piano", N(0, 60), N(960, 64), N(1920, 67)));

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Equal([N(0, 60, velocity: 70), N(960, 64), N(1440, 65), N(1920, 67)], result.Merged.Tracks.Single().Items);
    }

    [Fact]
    public void Merge_SameChangeOnBothSides_IsNotAConflict()
    {
        var b = Song(Track("Piano", N(0, 60)));
        var o = Song(Track("Piano", N(0, 60, velocity: 50), N(480, 62)));

        var result = _merger.Merge(b, o, o);

        Assert.False(result.HasConflicts);
        Assert.Equal(o.Tracks[0].Items, result.Merged.Tracks[0].Items);
    }

    [Fact]
    public void Merge_DifferentChangesToSameNote_ConflictKeepsOurs()
    {
        var b = Song(Track("Piano", N(0, 60)));
        var o = Song(Track("Piano", N(0, 60, velocity: 50)));
        var t = Song(Track("Piano", N(0, 60, velocity: 120)));

        var result = _merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Equal("Piano", conflict.Track);
        Assert.Contains("changed differently", conflict.Description, StringComparison.Ordinal);
        Assert.Equal(50, result.Merged.Tracks[0].Items.Single().Value);
        Assert.Equal(120, conflict.Theirs.Single().Value);
    }

    [Fact]
    public void Merge_RemovedVersusChanged_IsConflict()
    {
        var b = Song(Track("Piano", N(0, 60), N(480, 62)));
        var o = Song(Track("Piano", N(0, 60)));
        var t = Song(Track("Piano", N(0, 60), N(480, 62, 960)));

        var result = _merger.Merge(b, o, t);

        Assert.Contains("removed in ours", Assert.Single(result.Conflicts).Description, StringComparison.Ordinal);
        Assert.Single(result.Merged.Tracks[0].Items);
    }

    [Fact]
    public void Merge_BothInsertSameSlotWithDifferentVelocity_IsConflict()
    {
        var b = Song(Track("Piano"));
        var o = Song(Track("Piano", N(0, 60, velocity: 10)));
        var t = Song(Track("Piano", N(0, 60, velocity: 20)));

        var result = _merger.Merge(b, o, t);

        Assert.Contains("added on both sides", Assert.Single(result.Conflicts).Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_BothInsertDifferentNotesAtSameTick_UnionsWithoutConflict()
    {
        var b = Song(Track("Piano"));
        var o = Song(Track("Piano", N(0, 60)));
        var t = Song(Track("Piano", N(0, 64)));

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Equal(2, result.Merged.Tracks[0].Items.Count);
    }

    [Fact]
    public void Merge_TracksAddedOnEachSide_AreBothKept()
    {
        var b = Song(Track("Piano", N(0, 60)));
        var o = Song(Track("Piano", N(0, 60)), Track("Bass", N(0, 36)));
        var t = Song(Track("Piano", N(0, 60)), Track("Drums", N(0, 38, channel: 9)));

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        Assert.Equal(["Piano", "Bass", "Drums"], result.Merged.Tracks.Select(x => x.Name));
    }

    [Fact]
    public void Merge_TrackDeletedOnOneSideUnchangedOnOther_IsDeleted()
    {
        var b = Song(Track("Piano", N(0, 60)), Track("Bass", N(0, 36)));
        var o = Song(Track("Piano", N(0, 60)));

        var result = _merger.Merge(b, o, b);

        Assert.False(result.HasConflicts);
        Assert.Equal("Piano", Assert.Single(result.Merged.Tracks).Name);
    }

    [Fact]
    public void Merge_TrackDeletedVersusModified_ConflictKeepsModified()
    {
        var b = Song(Track("Piano", N(0, 60)), Track("Bass", N(0, 36)));
        var o = Song(Track("Piano", N(0, 60)));
        var t = Song(Track("Piano", N(0, 60)), Track("Bass", N(0, 36), N(480, 38)));

        var result = _merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("deleted in ours but modified in theirs", conflict.Description, StringComparison.Ordinal);
        Assert.Equal(2, result.Merged.Tracks.Count);
    }

    [Fact]
    public void Merge_TempoChangedOnBothSidesDifferently_IsConflictInTempoMap()
    {
        var b = Song([MidiItem.Tempo(0, 500_000)], Track("Piano", N(0, 60)));
        var o = Song([MidiItem.Tempo(0, 400_000)], Track("Piano", N(0, 60)));
        var t = Song([MidiItem.Tempo(0, 600_000)], Track("Piano", N(0, 60)));

        var result = _merger.Merge(b, o, t);

        Assert.Equal(MidiDiff.TempoMapLabel, Assert.Single(result.Conflicts).Track);
        Assert.Equal(400_000, result.Merged.Conductor.Single().Value);
    }

    [Fact]
    public void Merge_AdjacentConflicts_AreCoalescedIntoOneRegion()
    {
        var b = Song(Track("Piano", N(0, 60, 960), N(480, 64, 960)));
        var o = Song(Track("Piano", N(0, 60, 960, 1), N(480, 64, 960, 1)));
        var t = Song(Track("Piano", N(0, 60, 960, 2), N(480, 64, 960, 2)));

        var region = Assert.Single(_merger.Merge(b, o, t).Conflicts);

        Assert.Equal(0, region.StartTick);
        Assert.Equal(1440, region.EndTick);
        Assert.Equal(2, region.Ours.Count);
    }

    [Fact]
    public void Merge_DifferentDivisions_Throws()
    {
        var b = Song(Track("Piano"));
        var o = new SongModel(1, 96, [], [Track("Piano")]);

        Assert.Throws<InvalidOperationException>(() => _merger.Merge(b, o, b));
    }

    [Fact]
    public void Merge_ResultRoundTripsThroughSmf()
    {
        var b = Song(Track("Piano", N(0, 60), Cc(0, 64, 127)));
        var o = Song(Track("Piano", N(0, 60), Cc(0, 64, 127), N(480, 62)));
        var t = Song(Track("Piano", N(0, 60), Cc(0, 64, 0)));

        var merged = _merger.Merge(b, o, t).Merged;
        var reread = RoundTrip(merged);

        Assert.True(MidiDiff.Compare(merged, reread).IsEmpty);
        Assert.Contains(reread.Tracks[0].Items, i => i.Kind == ItemKind.ControlChange && i.Value == 0);
    }

    [Fact]
    public void Merge_OursMovesNoteTheirsChangesVelocity_IsChangeConflictNotRemoval()
    {
        var merger = new ThreeWayMerger(new DiffOptions { MoveWindow = 480 });
        var b = Song(Track("Piano", N(0, 60)));
        var o = Song(Track("Piano", N(480, 60)));
        var t = Song(Track("Piano", N(0, 60, velocity: 50)));

        var result = merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("changed differently", conflict.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("removed", conflict.Description, StringComparison.Ordinal);
        Assert.Equal(N(0, 60), Assert.Single(conflict.Base));
        var moved = Assert.Single(result.Merged.Tracks[0].Items);
        Assert.Equal(480, moved.Tick);
        Assert.Equal(100, moved.Value);

        var reread = RoundTrip(result.Merged);
        Assert.Equal(480, Assert.Single(reread.Tracks[0].Items).Tick);
    }

    [Fact]
    public void Merge_OursMovesNoteTheirsUnchanged_KeepsMove()
    {
        var merger = new ThreeWayMerger(new DiffOptions { MoveWindow = 480 });
        var b = Song(Track("Piano", N(0, 60), N(960, 64)));
        var o = Song(Track("Piano", N(480, 60), N(960, 64)));

        var result = merger.Merge(b, o, b);

        Assert.False(result.HasConflicts);
        Assert.Equal([N(480, 60), N(960, 64)], result.Merged.Tracks[0].Items);

        var reread = RoundTrip(result.Merged);
        Assert.Equal([N(480, 60), N(960, 64)], reread.Tracks[0].Items.Select(i => N(i.Tick, i.Key, i.Duration, i.Value)));
    }

    [Fact]
    public void Merge_OursInsertsAtSlotTheirsMovedNoteTo_ReportsOverlapConflict()
    {
        var merger = new ThreeWayMerger(new DiffOptions { MoveWindow = 480 });
        var b = Song(Track("Piano", N(0, 60)));
        var o = Song(Track("Piano", N(0, 60), N(480, 60, 240)));
        var t = Song(Track("Piano", N(480, 60)));

        var result = merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("overlaps another note of the same pitch", conflict.Description, StringComparison.Ordinal);
        Assert.Equal(2, conflict.Ours.Count);
        Assert.Equal(480, conflict.StartTick);
        Assert.Equal(960, conflict.EndTick);

        var reread = RoundTrip(result.Merged);
        Assert.Equal(2, reread.Tracks[0].Items.Count(i => i.Kind == ItemKind.Note && i.Tick == 480 && i.Key == 60));
    }
}
