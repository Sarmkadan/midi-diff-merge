using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class ProgramChangeTests
{
    private static readonly ThreeWayMerger _merger = new();

    private static MidiItem Pc(long tick, int program, int channel = 0) =>
        new(ItemKind.ProgramChange, tick, channel, program, 0);

    [Fact]
    public void Diff_ProgramReplacedAtSameTick_IsOneChange()
    {
        var a = Song(Track("Synth", Pc(0, 10)));
        var b = Song(Track("Synth", Pc(0, 11)));

        var changes = MidiDiff.Compare(a, b).Tracks.Single().Changes;

        var change = Assert.Single(changes);
        Assert.Equal(ChangeKind.Changed, change.Kind);
    }

    [Fact]
    public void Diff_ProgramOnDifferentChannels_AreIndependent()
    {
        var a = Song(Track("Synth", Pc(0, 10, channel: 0)));
        var b = Song(Track("Synth", Pc(0, 10, channel: 1)));

        var changes = MidiDiff.Compare(a, b).Tracks.Single().Changes;

        Assert.Equal(2, changes.Count);
        Assert.Single(changes, c => c.Kind == ChangeKind.Removed && c.Before!.Channel == 0);
        Assert.Single(changes, c => c.Kind == ChangeKind.Added && c.After!.Channel == 1);
    }

    [Fact]
    public void Diff_ProgramAtDifferentTicks_IsRemovedAndAdded()
    {
        var a = Song(Track("Synth", Pc(0, 10)));
        var b = Song(Track("Synth", Pc(1920, 10)));

        var changes = MidiDiff.Compare(a, b, DiffOptions.Exact).Tracks.Single().Changes;

        Assert.Equal(2, changes.Count);
        Assert.Single(changes, c => c.Kind == ChangeKind.Removed && c.Before!.Tick == 0);
        Assert.Single(changes, c => c.Kind == ChangeKind.Added && c.After!.Tick == 1920);
    }

    [Fact]
    public void FormatText_ProgramChange_ShowsOldAndNewProgram()
    {
        var a = Song(Track("Synth", Pc(0, 10)));
        var b = Song(Track("Synth", Pc(0, 11)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, b));

        var line = text.Split('\n').Single(l => l.Contains("program 10 -> 11", StringComparison.Ordinal));
        Assert.StartsWith("~ ", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_BothSidesChangeProgramDifferently_IsConflictKeepingOurs()
    {
        var b = Song(Track("Synth", Pc(0, 10)));
        var o = Song(Track("Synth", Pc(0, 11)));
        var t = Song(Track("Synth", Pc(0, 12)));

        var result = _merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("program change", conflict.Description, StringComparison.Ordinal);
        var program = Assert.Single(result.Merged.Tracks.Single().Items, i => i.Kind == ItemKind.ProgramChange);
        Assert.Equal(11, program.Key);
    }

    [Fact]
    public void Merge_OneSideChangesProgram_TakesIt()
    {
        var b = Song(Track("Synth", Pc(0, 10)));
        var o = Song(Track("Synth", Pc(0, 10)));
        var t = Song(Track("Synth", Pc(0, 12)));

        var result = _merger.Merge(b, o, t);

        Assert.False(result.HasConflicts);
        var program = Assert.Single(result.Merged.Tracks.Single().Items);
        Assert.Equal(12, program.Key);
    }

    [Fact]
    public void Merge_BothSidesChangeProgramIdentically_NoConflict()
    {
        var b = Song(Track("Synth", Pc(0, 10)));
        var o = Song(Track("Synth", Pc(0, 11)));

        var result = _merger.Merge(b, o, o);

        Assert.False(result.HasConflicts);
        var program = Assert.Single(result.Merged.Tracks.Single().Items);
        Assert.Equal(11, program.Key);
    }

    [Fact]
    public void Merge_BothSidesInsertDifferentProgramAtSameTick_IsConflict()
    {
        var b = Song(Track("Synth"));
        var o = Song(Track("Synth", Pc(0, 11)));
        var t = Song(Track("Synth", Pc(0, 12)));

        var result = _merger.Merge(b, o, t);

        var conflict = Assert.Single(result.Conflicts);
        Assert.Contains("added on both sides", conflict.Description, StringComparison.Ordinal);
        var program = Assert.Single(result.Merged.Tracks.Single().Items);
        Assert.Equal(11, program.Key);
    }

    [Fact]
    public void SameIdentity_CcStillDistinguishesControllers()
    {
        var options = DiffOptions.Exact;

        Assert.False(options.SameIdentity(Cc(0, 7, 100), Cc(0, 10, 100)));
        Assert.True(options.SameIdentity(Pc(0, 10), Pc(0, 11)));
    }
}
