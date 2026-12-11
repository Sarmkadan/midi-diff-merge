using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

/// <summary>
/// Algebraic laws of <see cref="ThreeWayMerger"/> checked on deterministic random songs for seeds 1 to 50.
/// </summary>
public class MergePropertyTests
{
    private const int Grid = 120;
    private const int GridSlots = 41;
    private const int TrackEnd = 6000;
    private const int BarTicks = 4 * Ppq;
    private static readonly ThreeWayMerger _merger = new();

    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 50).Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_OnlyOursChanged_EqualsOurs(int seed)
    {
        var rng = new Random(seed);
        var b = RandomSong(rng);
        var x = Mutate(rng, b);

        var result = _merger.Merge(b, x, b);

        Assert.False(result.HasConflicts);
        AssertSameSong(x, result.Merged);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_OnlyTheirsChanged_EqualsTheirs(int seed)
    {
        var rng = new Random(seed);
        var b = RandomSong(rng);
        var y = Mutate(rng, b);

        var result = _merger.Merge(b, b, y);

        Assert.False(result.HasConflicts);
        AssertSameSong(y, result.Merged);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_SameChangeBothSides_EqualsThatChange(int seed)
    {
        var rng = new Random(seed);
        var b = RandomSong(rng);
        var x = Mutate(rng, b);

        var result = _merger.Merge(b, x, x);

        Assert.False(result.HasConflicts);
        AssertSameSong(x, result.Merged);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_NothingChanged_EqualsBase(int seed)
    {
        var b = RandomSong(new Random(seed));

        var result = _merger.Merge(b, b, b);

        Assert.False(result.HasConflicts);
        AssertSameSong(b, result.Merged);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_CleanMerge_IsSymmetric(int seed)
    {
        var rng = new Random(seed);
        var b = RandomSong(rng);
        var x = Mutate(rng, b);
        var y = Mutate(rng, b);

        var xy = _merger.Merge(b, x, y);
        if (xy.HasConflicts)
        {
            return;
        }

        var yx = _merger.Merge(b, y, x);
        Assert.False(yx.HasConflicts);
        AssertSameTracksByName(xy.Merged, yx.Merged);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_ConflictCount_IsSymmetric(int seed)
    {
        var rng = new Random(seed);
        var b = RandomSong(rng);
        var x = Mutate(rng, b);
        var y = Mutate(rng, b);

        var xy = _merger.Merge(b, x, y);
        var yx = _merger.Merge(b, y, x);

        Assert.Equal(xy.Conflicts.Count, yx.Conflicts.Count);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_Result_SurvivesSmfRoundTrip(int seed)
    {
        var rng = new Random(seed);
        var b = RandomSong(rng);
        var x = Mutate(rng, b);
        var y = Mutate(rng, b);

        var merged = _merger.Merge(b, x, y).Merged;

        AssertSameSong(merged, RoundTrip(merged));
    }

    private static void AssertSameSong(SongModel expected, SongModel actual)
    {
        Assert.Equal(expected.Conductor, actual.Conductor);
        Assert.Equal(expected.Tracks.Select(t => t.Name), actual.Tracks.Select(t => t.Name));
        for (var i = 0; i < expected.Tracks.Count; i++)
        {
            Assert.Equal(expected.Tracks[i].Items, actual.Tracks[i].Items);
        }
    }

    // Track order follows ours in a merge, so the comparison matches tracks by name.
    private static void AssertSameTracksByName(SongModel expected, SongModel actual)
    {
        Assert.Equal(expected.Conductor, actual.Conductor);
        Assert.Equal(
            expected.Tracks.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal),
            actual.Tracks.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
        foreach (var track in expected.Tracks)
        {
            Assert.Equal(track.Items, actual.Tracks.Single(t => t.Name == track.Name).Items);
        }
    }

    private static SongModel RandomSong(Random rng)
    {
        var tracks = new List<TrackModel>();
        var trackCount = rng.Next(1, 5);
        for (var t = 0; t < trackCount; t++)
        {
            var items = new List<MidiItem>();
            var noteCount = rng.Next(0, 61);
            for (var n = 0; n < noteCount; n++)
            {
                TryAddNote(rng, items, t);
            }

            var ccCount = rng.Next(0, 6);
            for (var c = 0; c < ccCount; c++)
            {
                var tick = rng.Next(0, GridSlots) * Grid;
                var controller = rng.Next(1, 120);
                if (!items.Any(i => i.Kind == ItemKind.ControlChange && i.Tick == tick && i.Key == controller))
                {
                    items.Add(Cc(tick, controller, rng.Next(0, 128), t));
                }
            }

            var programCount = rng.Next(0, 3);
            for (var p = 0; p < programCount; p++)
            {
                var tick = rng.Next(0, GridSlots) * Grid;
                if (!items.Any(i => i.Kind == ItemKind.ProgramChange && i.Tick == tick))
                {
                    items.Add(new MidiItem(ItemKind.ProgramChange, tick, t, rng.Next(0, 128), 0));
                }
            }

            var name = "T" + t;
            tracks.Add(new TrackModel(name, items, [MidiEvent.TrackName(0, name)], TrackEnd));
        }

        var conductor = new List<MidiItem> { MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2) };
        var extraTempos = rng.Next(0, 4);
        var bars = new List<int>();
        while (bars.Count < extraTempos)
        {
            var bar = rng.Next(1, 6);
            if (!bars.Contains(bar))
            {
                bars.Add(bar);
                conductor.Add(MidiItem.Tempo(bar * BarTicks, rng.Next(300_000, 900_001)));
            }
        }

        return new SongModel(1, Ppq, conductor, tracks);
    }

    // Returns a copy of the song with one to three random edits applied to its items; the conductor stays unchanged
    // except for tempo values. Edits that have no valid target for the chosen item are skipped.
    private static SongModel Mutate(Random rng, SongModel song)
    {
        var tracks = song.Tracks.Select(t => t.Items.ToList()).ToList();
        var conductor = song.Conductor.ToList();
        var edits = rng.Next(1, 4);
        for (var e = 0; e < edits; e++)
        {
            var trackIndex = rng.Next(tracks.Count);
            var items = tracks[trackIndex];
            var notes = Indexes(items, ItemKind.Note);
            var tempos = Indexes(conductor, ItemKind.Tempo);

            switch (rng.Next(5))
            {
                case 0:
                    if (items.Count > 0)
                    {
                        items.RemoveAt(rng.Next(items.Count));
                    }

                    break;
                case 1:
                    if (notes.Count > 0)
                    {
                        var i = notes[rng.Next(notes.Count)];
                        var velocity = items[i].Value;
                        while (velocity == items[i].Value)
                        {
                            velocity = rng.Next(1, 128);
                        }

                        items[i] = items[i] with { Value = velocity };
                    }

                    break;
                case 2:
                    if (notes.Count > 0)
                    {
                        var i = notes[rng.Next(notes.Count)];
                        var candidate = items[i] with { Duration = rng.Next(60, 961) };
                        if (candidate.Duration != items[i].Duration && IsFree(items, candidate, i))
                        {
                            items[i] = candidate;
                        }
                    }

                    break;
                case 3:
                    TryAddNote(rng, items, trackIndex);
                    break;
                default:
                    if (tempos.Count > 0)
                    {
                        var i = tempos[rng.Next(tempos.Count)];
                        var value = conductor[i].Value;
                        while (value == conductor[i].Value)
                        {
                            value = rng.Next(300_000, 900_001);
                        }

                        conductor[i] = conductor[i] with { Value = value };
                    }

                    break;
            }
        }

        var mutatedTracks = song.Tracks.Select((t, i) => new TrackModel(t.Name, tracks[i], t.Others, t.EndTick));
        return new SongModel(song.Format, song.Division, conductor, mutatedTracks);
    }

    private static void TryAddNote(Random rng, List<MidiItem> items, int channel)
    {
        var tick = rng.Next(0, GridSlots) * Grid;
        var pitch = rng.Next(36, 85);
        var duration = rng.Next(60, 961);
        var candidate = N(tick, pitch, duration, rng.Next(1, 128), channel);
        if (IsFree(items, candidate, -1))
        {
            items.Add(candidate);
        }
    }

    // A note may not share its pitch with another note it overlaps (same-tick notes overlap too, since durations are positive).
    private static bool IsFree(List<MidiItem> items, MidiItem candidate, int ignoredIndex)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var other = items[i];
            if (i != ignoredIndex && other.Kind == ItemKind.Note && other.Key == candidate.Key
                && other.Tick < candidate.EndTick && candidate.Tick < other.EndTick)
            {
                return false;
            }
        }

        return true;
    }

    private static List<int> Indexes(List<MidiItem> items, ItemKind kind)
    {
        var result = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Kind == kind)
            {
                result.Add(i);
            }
        }

        return result;
    }
}
