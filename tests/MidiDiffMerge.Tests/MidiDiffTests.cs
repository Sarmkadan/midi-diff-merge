using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class MidiDiffTests
{
    [Fact]
    public void Compare_IdenticalSongs_IsEmpty()
    {
        var a = Song(Track("Piano", N(0, 60), N(480, 62)));

        Assert.True(MidiDiff.Compare(a, RoundTrip(a)).IsEmpty);
    }

    [Fact]
    public void Compare_ReportsAddedRemovedAndChangedNotes()
    {
        var a = Song(Track("Piano", N(0, 60), N(480, 62), N(960, 64)));
        var b = Song(Track("Piano", N(0, 60, velocity: 80), N(960, 64), N(1440, 65)));

        var changes = MidiDiff.Compare(a, b).Tracks.Single().Changes;

        Assert.Equal(3, changes.Count);
        Assert.Equal(ChangeKind.Changed, changes[0].Kind);
        Assert.Equal(80, changes[0].After!.Value);
        Assert.Equal(ChangeKind.Removed, changes[1].Kind);
        Assert.Equal(62, changes[1].Before!.Key);
        Assert.Equal(ChangeKind.Added, changes[2].Kind);
        Assert.Equal(65, changes[2].After!.Key);
    }

    [Fact]
    public void Compare_AlignsTracksByNameEvenWhenReordered()
    {
        var a = Song(Track("Bass", N(0, 36)), Track("Lead", N(0, 72)));
        var b = Song(Track("Lead", N(0, 72)), Track("Bass", N(0, 36)));

        var diff = MidiDiff.Compare(a, b);

        Assert.True(diff.IsEmpty);
        Assert.All(diff.Tracks, t => Assert.Equal(TrackStatus.Modified, t.Status));
    }

    [Fact]
    public void Compare_AlignsUnnamedTracksByChannel()
    {
        var a = Song(Track(null, N(0, 36, channel: 1)), Track(null, N(0, 72, channel: 2)));
        var b = Song(Track(null, N(0, 72, channel: 2)), Track(null, N(0, 36, channel: 1), N(480, 38, channel: 1)));

        var diff = MidiDiff.Compare(a, b);

        var changed = Assert.Single(diff.Tracks, t => !t.IsEmpty);
        Assert.Equal("channel 2", changed.Label);
        Assert.Equal(ChangeKind.Added, Assert.Single(changed.Changes).Kind);
    }

    [Fact]
    public void Compare_TrackOnlyOnOneSide_IsAddedOrRemoved()
    {
        var a = Song(Track("Drums", N(0, 36, channel: 9)));
        var b = Song(Track("Drums", N(0, 36, channel: 9)), Track("Pad", N(0, 48)));

        var added = Assert.Single(MidiDiff.Compare(a, b).Tracks, t => !t.IsEmpty);
        var removed = Assert.Single(MidiDiff.Compare(b, a).Tracks, t => !t.IsEmpty);

        Assert.Equal(TrackStatus.Added, added.Status);
        Assert.Equal(TrackStatus.Removed, removed.Status);
    }

    [Fact]
    public void Compare_QuantiseAndTolerances_HideHumanisation()
    {
        var a = Song(Track("Keys", N(0, 60, 480, 100), N(480, 62, 480, 100)));
        var b = Song(Track("Keys", N(7, 60, 470, 103), N(475, 62, 490, 97)));

        Assert.False(MidiDiff.Compare(a, b).IsEmpty);
        var loose = new DiffOptions { Quantize = 120, DurationTolerance = 0, VelocityTolerance = 3 };
        Assert.True(MidiDiff.Compare(a, b, loose).IsEmpty);
    }

    [Fact]
    public void Compare_OnsetTolerance_TurnsMoveIntoChange()
    {
        var a = Song(Track("Keys", N(0, 60)));
        var b = Song(Track("Keys", N(10, 60)));

        var exact = MidiDiff.Compare(a, b).Tracks.Single().Changes;
        var tolerant = MidiDiff.Compare(a, b, new DiffOptions { OnsetTolerance = 20 }).Tracks.Single().Changes;

        Assert.Equal(2, exact.Count);
        Assert.Empty(tolerant);
    }

    [Fact]
    public void Compare_MoveWithinWindow_IsSingleChange()
    {
        var a = Song(Track("Keys", N(0, 60), N(960, 64)));
        var b = Song(Track("Keys", N(480, 60), N(960, 64)));

        var withoutMoves = MidiDiff.Compare(a, b).Tracks.Single().Changes;
        var withMoves = MidiDiff.Compare(a, b, new DiffOptions { MoveWindow = 480 }).Tracks.Single().Changes;

        Assert.Equal([ChangeKind.Removed, ChangeKind.Added], withoutMoves.Select(c => c.Kind));
        var move = Assert.Single(withMoves);
        Assert.Equal(ChangeKind.Changed, move.Kind);
        Assert.Equal(0, move.Before!.Tick);
        Assert.Equal(480, move.After!.Tick);
    }

    [Fact]
    public void Compare_MoveOutsideWindow_StaysRemovedAndAdded()
    {
        var a = Song(Track("Keys", N(0, 60)));
        var b = Song(Track("Keys", N(960, 60)));

        var changes = MidiDiff.Compare(a, b, new DiffOptions { MoveWindow = 480 }).Tracks.Single().Changes;

        Assert.Equal([ChangeKind.Removed, ChangeKind.Added], changes.Select(c => c.Kind));
    }

    [Fact]
    public void Compare_OffVelocity_ReportedOnlyWhenFlagIsSet()
    {
        var a = Song(Track("Lead", N(0, 60) with { OffVelocity = 20 }));
        var b = Song(Track("Lead", N(0, 60) with { OffVelocity = 90 }));

        Assert.True(MidiDiff.Compare(a, b).IsEmpty);
        var change = Assert.Single(MidiDiff.Compare(a, b, new DiffOptions { CompareOffVelocity = true }).Tracks.Single().Changes);
        Assert.Equal(ChangeKind.Changed, change.Kind);
        Assert.Equal(90, change.After!.OffVelocity);
    }

    [Fact]
    public void Compare_CcProgramTempoAndTimeSignatureChanges()
    {
        var a = Song([MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2)],
            Track("Synth", Cc(0, 7, 100), new MidiItem(ItemKind.ProgramChange, 0, 0, 10, 0)));
        var b = Song([MidiItem.Tempo(0, 400_000), MidiItem.TimeSignature(0, 3, 2)],
            Track("Synth", Cc(0, 7, 90), new MidiItem(ItemKind.ProgramChange, 0, 0, 11, 0)));

        var diff = MidiDiff.Compare(a, b);

        Assert.Equal(2, diff.TempoMap.Changes.Count);
        Assert.Equal(ChangeKind.Changed, diff.TempoMap.Changes.Single(c => c.Before!.Kind == ItemKind.Tempo).Kind);
        var synth = diff.Tracks.Single().Changes;
        Assert.Contains(synth, c => c.Kind == ChangeKind.Changed && c.Before!.Kind == ItemKind.ControlChange);
        var program = Assert.Single(synth, c => c.Before?.Kind == ItemKind.ProgramChange || c.After?.Kind == ItemKind.ProgramChange);
        Assert.Equal(ChangeKind.Changed, program.Kind);
        Assert.Equal(10, program.Before!.Key);
        Assert.Equal(11, program.After!.Key);
    }

    [Fact]
    public void ItemAligner_LargeInputs_StaysCorrectWithPrefixAndSuffixTrimming()
    {
        var a = Enumerable.Range(0, 2000).Select(i => N(i * 10L, 40 + (i % 40))).ToList();
        var b = a.Take(1000).Append(N(10_005, 99)).Concat(a.Skip(1001)).ToList();

        var map = ItemAligner.Align(a, b, DiffOptions.Exact);

        Assert.Equal(-1, map[1000]);
        Assert.Equal(1999, map.Count(x => x >= 0));
        Assert.Equal([1000], ItemAligner.Unmatched(map, b.Count));
    }

    [Fact]
    public void FormatText_UsesBarBeatPositionsAndNoteNames()
    {
        var a = Song(Track("Piano", N(0, 60)));
        var b = Song(Track("Piano", N(0, 60), N(1920 + 480, 64, 240, 90)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, b), "a.mid", "b.mid");

        Assert.Contains("@@ Piano @@", text, StringComparison.Ordinal);
        Assert.Contains("+ 2:2", text, StringComparison.Ordinal);
        Assert.Contains("note E4 vel 90 len 0.5 beats (240t) ch1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatJson_ProducesParseableDocument()
    {
        var a = Song(Track("Piano", N(0, 60)));
        var b = Song(Track("Piano", N(0, 61)));

        using var doc = System.Text.Json.JsonDocument.Parse(ReportFormatter.FormatJson(MidiDiff.Compare(a, b)));

        Assert.False(doc.RootElement.GetProperty("identical").GetBoolean());
        var changes = doc.RootElement.GetProperty("tracks")[0].GetProperty("changes");
        Assert.Equal(2, changes.GetArrayLength());
        Assert.Equal("1:1", changes[0].GetProperty("position").GetString());
    }

    [Fact]
    public void FormatText_TimeSignatureAtBar2OnOneSide_MovedNoteShowsBothPositionsExactly()
    {
        // Theirs switches to 3/4 at bar 2 and moves the bar-3 downbeat note to the bar-3 downbeat of its new meter.
        var a = Song(Track("Piano", N(3840, 60)));
        var b = Song([MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2), MidiItem.TimeSignature(1920, 3, 2)], Track("Piano", N(3360, 60)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, b, new DiffOptions { MoveWindow = 1920 }), "a.mid", "b.mid");

        Assert.Equal(
            "--- a.mid\n+++ b.mid\n@@ (tempo map) @@\n+ 2:1        time signature 3/4\n@@ Piano @@\n" +
            "~ 3:1        note C4 vel 100 len 1 beat (480t) ch1 | moved 3:1 -> 3:1\n",
            text);
    }

    [Fact]
    public void FormatText_TimeSignatureAtBar2OnOneSide_SecondsModeUsesEachSidesTempoMap()
    {
        var a = Song(Track("Piano", N(3840, 60)));
        var b = Song([MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2), MidiItem.TimeSignature(1920, 3, 2)], Track("Piano", N(3360, 60)));

        var text = ReportFormatter.FormatText(
            MidiDiff.Compare(a, b, new DiffOptions { MoveWindow = 1920 }), "a.mid", "b.mid", ReportFormatter.PositionStyle.Seconds);

        Assert.Equal(
            "--- a.mid\n+++ b.mid\n@@ (tempo map) @@\n+ 2.000 s    time signature 3/4\n@@ Piano @@\n" +
            "~ 4.000 s    note C4 vel 100 len 1 beat (480t) ch1 | moved 4.000 s -> 3.500 s\n",
            text);
    }

    [Fact]
    public void FormatText_TimeSignatureOffBarline_PrintsWarningWithPositionInPreviousMeter()
    {
        // 3/4 starts at tick 2400, which is beat 2 of bar 2 in 4/4.
        var a = Song(Track("Piano", N(0, 60)));
        var b = Song([MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2), MidiItem.TimeSignature(2400, 3, 2)], Track("Piano", N(0, 60)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, b), "a.mid", "b.mid");

        Assert.Equal(
            "--- a.mid\n+++ b.mid\n" +
            "warning: b.mid: time signature 3/4 at 2:2 is not on a barline of 4/4; the partial bar before it counts as a full bar\n" +
            "@@ (tempo map) @@\n+ 3:1        time signature 3/4\n",
            text);
    }

    [Fact]
    public void FormatJson_TimeSignatureOffBarline_ListsWarning()
    {
        var a = Song(Track("Piano", N(0, 60)));
        var b = Song([MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2), MidiItem.TimeSignature(2400, 3, 2)], Track("Piano", N(0, 60)));

        using var doc = System.Text.Json.JsonDocument.Parse(ReportFormatter.FormatJson(MidiDiff.Compare(a, b)));

        Assert.Equal(
            "right: time signature 3/4 at 2:2 is not on a barline of 4/4; the partial bar before it counts as a full bar",
            doc.RootElement.GetProperty("warnings")[0].GetString());
    }
}
