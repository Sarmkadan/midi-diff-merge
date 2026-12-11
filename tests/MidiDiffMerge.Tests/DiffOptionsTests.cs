using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class DiffOptionsTests
{
    [Fact]
    public void Snap_QuantizeZero_ReturnsTicksUnchanged()
    {
        var options = new DiffOptions { Quantize = 0 };

        Assert.Equal(61, options.Snap(61));
        Assert.Equal(-7, options.Snap(-7));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(59, 0)]
    [InlineData(60, 120)]
    [InlineData(61, 120)]
    [InlineData(119, 120)]
    [InlineData(180, 240)]
    [InlineData(-60, -120)]
    public void Snap_Quantize120_RoundsHalfAwayFromZero(long ticks, long expected)
    {
        var options = new DiffOptions { Quantize = 120 };

        Assert.Equal(expected, options.Snap(ticks));
    }

    [Fact]
    public void SameIdentity_DifferentChannelKeyOrKind_IsFalse()
    {
        var options = new DiffOptions { OnsetTolerance = 1000 };
        var a = N(0, 60);

        Assert.False(options.SameIdentity(a, N(0, 60, channel: 1)));
        Assert.False(options.SameIdentity(a, N(0, 61)));
        Assert.False(options.SameIdentity(a, Cc(0, 60, 100)));
    }

    [Fact]
    public void SameIdentity_OnsetWithinToleranceAfterSnapping()
    {
        // 10 snaps to 0 and 110 snaps to 120, so the snapped distance is 120 even though the raw distance is 100.
        var a = N(10, 60);
        var b = N(110, 60);

        Assert.False(new DiffOptions { Quantize = 120, OnsetTolerance = 0 }.SameIdentity(a, b));
        Assert.True(new DiffOptions { Quantize = 120, OnsetTolerance = 120 }.SameIdentity(a, b));
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(59, 120)]
    [InlineData(10, 110)]
    [InlineData(0, 200)]
    [InlineData(480, 481)]
    public void SameIdentity_IsSymmetric(long tickA, long tickB)
    {
        var options = new DiffOptions { Quantize = 120, OnsetTolerance = 60 };
        var a = N(tickA, 60);
        var b = N(tickB, 60);

        Assert.Equal(options.SameIdentity(a, b), options.SameIdentity(b, a));
    }

    [Fact]
    public void Equivalent_NoteDurationToleranceBoundary()
    {
        var a = N(0, 60, duration: 480);
        var b = N(0, 60, duration: 485);

        Assert.False(new DiffOptions { DurationTolerance = 4 }.Equivalent(a, b));
        Assert.True(new DiffOptions { DurationTolerance = 5 }.Equivalent(a, b));
    }

    [Fact]
    public void Equivalent_VelocityToleranceBoundary()
    {
        var a = N(0, 60, velocity: 100);
        var b = N(0, 60, velocity: 105);

        Assert.False(new DiffOptions { VelocityTolerance = 4 }.Equivalent(a, b));
        Assert.True(new DiffOptions { VelocityTolerance = 5 }.Equivalent(a, b));
    }

    [Fact]
    public void Equivalent_DurationSnappedBeforeComparison()
    {
        // 470 and 490 both snap to 480 on a 120 grid, so they are equal even with zero tolerance.
        var a = N(0, 60, duration: 470);
        var b = N(0, 60, duration: 490);

        Assert.True(new DiffOptions { Quantize = 120, DurationTolerance = 0 }.Equivalent(a, b));
    }

    [Fact]
    public void Equivalent_TempoValuesCompareExactly()
    {
        var a = MidiItem.Tempo(0, 500_000);
        var b = MidiItem.Tempo(0, 500_001);

        Assert.False(new DiffOptions { VelocityTolerance = 10 }.Equivalent(a, b));
    }

    [Fact]
    public void Equivalent_CcIgnoresVelocityTolerance()
    {
        var a = Cc(0, 7, 64);
        var b = Cc(0, 7, 65);

        Assert.False(new DiffOptions { VelocityTolerance = 5 }.Equivalent(a, b));
    }

    [Fact]
    public void Equivalent_DifferentIdentityIsNeverEquivalent()
    {
        var a = N(0, 60);
        var otherKey = N(0, 61);
        var otherChannel = N(0, 60, channel: 1);
        var options = new DiffOptions { OnsetTolerance = 1000, DurationTolerance = 1000, VelocityTolerance = 1000 };

        Assert.False(options.Equivalent(a, otherKey));
        Assert.False(options.Equivalent(a, otherChannel));
    }

    [Fact]
    public void Exact_IsSharedInstanceWithZeroTolerances()
    {
        var exact = DiffOptions.Exact;

        Assert.Same(exact, DiffOptions.Exact);
        Assert.Equal(0, exact.Quantize);
        Assert.Equal(0, exact.OnsetTolerance);
        Assert.Equal(0, exact.MoveWindow);
        Assert.Equal(0, exact.DurationTolerance);
        Assert.Equal(0, exact.VelocityTolerance);
        Assert.False(exact.CompareOffVelocity);
    }

    [Fact]
    public void SameIdentity_NullArguments_Throw()
    {
        var options = DiffOptions.Exact;
        var note = N(0, 60);

        Assert.Throws<ArgumentNullException>(() => options.SameIdentity(null!, note));
        Assert.Throws<ArgumentNullException>(() => options.SameIdentity(note, null!));
    }

    [Fact]
    public void Equivalent_NullArguments_Throw()
    {
        var options = DiffOptions.Exact;
        var note = N(0, 60);

        Assert.Throws<ArgumentNullException>(() => options.Equivalent(null!, note));
        Assert.Throws<ArgumentNullException>(() => options.Equivalent(note, null!));
    }
}
