using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class TrackAlignerTests
{
    [Fact]
    public void Align_BothEmpty_ReturnsEmpty()
    {
        var pairs = TrackAligner.Align([], []);

        Assert.Empty(pairs);
    }

    [Fact]
    public void Align_LeftEmpty_AllRightAreAdditions()
    {
        var pairs = TrackAligner.Align([], [Track(null), Track(null)]);

        Assert.Equal<TrackPair>([new(null, 0), new(null, 1)], pairs);
    }

    [Fact]
    public void Align_RightEmpty_AllLeftAreRemovals()
    {
        var pairs = TrackAligner.Align([Track(null), Track(null)], []);

        Assert.Equal<TrackPair>([new(0, null), new(1, null)], pairs);
    }

    [Fact]
    public void Align_DuplicateNames_FallBackToChannel()
    {
        var left = new[] { Track("Gtr", N(0, 60, channel: 0)), Track("Gtr", N(0, 60, channel: 1)) };
        var right = new[] { Track("Gtr", N(0, 60, channel: 1)), Track("Gtr", N(0, 60, channel: 0)) };

        var pairs = TrackAligner.Align(left, right);

        Assert.Equal<TrackPair>([new(0, 1), new(1, 0)], pairs);
    }

    [Fact]
    public void Align_DuplicateNameOnOneSideOnly_DoesNotUseNameMatch()
    {
        var left = new[] { Track("Gtr", N(0, 60, channel: 0)) };
        var right = new[] { Track("Gtr", N(0, 60, channel: 0)), Track("Gtr", N(0, 60, channel: 1)) };

        var pairs = TrackAligner.Align(left, right);

        Assert.Equal<TrackPair>([new(0, 0), new(null, 1)], pairs);
    }

    [Fact]
    public void Align_NameComparisonIsCaseSensitive()
    {
        var left = new[] { Track("Piano", N(0, 60)) };
        var right = new[] { Track("piano", N(0, 60)) };

        var pairs = TrackAligner.Align(left, right);

        Assert.Equal<TrackPair>([new(0, null), new(null, 0)], pairs);
    }

    [Fact]
    public void Align_NamedNeverPairsWithUnnamed()
    {
        var left = new[] { Track("Bass", N(0, 40, channel: 1)) };
        var right = new[] { Track(null, N(0, 40, channel: 1)) };

        var pairs = TrackAligner.Align(left, right);

        Assert.Equal<TrackPair>([new(0, null), new(null, 0)], pairs);
    }

    [Fact]
    public void Align_ChannellessUnnamedTracks_PairInOrder()
    {
        var left = new[] { Track(null), Track(null) };
        var right = new[] { Track(null), Track(null) };

        var pairs = TrackAligner.Align(left, right);

        Assert.Equal<TrackPair>([new(0, 0), new(1, 1)], pairs);
    }

    [Fact]
    public void Align_RightOnlyTrackIsInterleavedBeforeLaterMatch()
    {
        var left = new[] { Track("A", N(0, 60)), Track("C", N(0, 62)) };
        var right = new[] { Track("A", N(0, 60)), Track("B", N(0, 61)), Track("C", N(0, 62)) };

        var pairs = TrackAligner.Align(left, right);

        Assert.Equal<TrackPair>([new(0, 0), new(null, 1), new(1, 2)], pairs);
    }

    [Fact]
    public void Align_EveryIndexAppearsExactlyOnce()
    {
        // Seeded so the mix of named, duplicate-named, channel-less and unnamed tracks is reproducible.
        var random = new Random(20261211);
        string?[] names = [null, "", "Piano", "Gtr", "Bass"];
        var left = Enumerable.Range(0, 12).Select(_ => RandomTrack(random, names)).ToList();
        var right = Enumerable.Range(0, 12).Select(_ => RandomTrack(random, names)).ToList();

        var pairs = TrackAligner.Align(left, right);

        var leftIndices = pairs.Where(p => p.Left is not null).Select(p => p.Left!.Value).Order().ToList();
        var rightIndices = pairs.Where(p => p.Right is not null).Select(p => p.Right!.Value).Order().ToList();
        Assert.Equal(Enumerable.Range(0, 12), leftIndices);
        Assert.Equal(Enumerable.Range(0, 12), rightIndices);
    }

    private static TrackModel RandomTrack(Random random, string?[] names)
    {
        var name = names[random.Next(names.Length)];
        var channel = random.Next(-1, 4);
        return channel < 0
            ? Track(name)
            : Track(name, N(0, 60, channel: channel));
    }
}
