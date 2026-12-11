using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class ItemOrderTests
{
    [Fact]
    public void Order_SameSlotDifferentDuration_IsDeterministicRegardlessOfInputOrder()
    {
        var forward = Track("Piano", N(0, 60, 480), N(0, 60, 960));
        var reversed = Track("Piano", N(0, 60, 960), N(0, 60, 480));

        Assert.Equal(forward.Items, reversed.Items);
    }

    [Fact]
    public void Compare_SameNotesInDifferentInputOrder_IsEmpty()
    {
        var a = Song(Track("Piano", N(0, 60, 480), N(0, 60, 960)));
        var b = Song(Track("Piano", N(0, 60, 960), N(0, 60, 480)));

        Assert.True(MidiDiff.Compare(a, b).IsEmpty);
    }

    [Fact]
    public void Compare_SameControllerChangesInDifferentInputOrder_IsEmpty()
    {
        var a = Song(Track("Piano", Cc(0, 7, 10), Cc(0, 7, 90)));
        var b = Song(Track("Piano", Cc(0, 7, 90), Cc(0, 7, 10)));

        Assert.True(MidiDiff.Compare(a, b).IsEmpty);
    }
}
