using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

/// <summary>
/// Write, read and model pipeline invariants checked on deterministic random songs for seeds 1 to 150.
/// </summary>
public class SongPropertyTests
{
    private const int MaxTick = 4000;
    private static readonly ThreeWayMerger _merger = new();

    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 150).Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RoundTrip_PreservesModel(int seed)
    {
        var song = RandomSong(new Random(seed));

        var back = RoundTrip(song);

        Assert.True(MidiDiff.Compare(song, back).IsEmpty, $"seed {seed}");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Write_WithAndWithoutRunningStatus_DecodeToSameEvents(int seed)
    {
        var file = RandomSong(new Random(seed)).ToFile();

        var withRunningStatus = SmfReader.Read(SmfWriter.ToBytes(file, useRunningStatus: true));
        var withoutRunningStatus = SmfReader.Read(SmfWriter.ToBytes(file, useRunningStatus: false));

        Assert.Equal(withoutRunningStatus.Tracks.Count, withRunningStatus.Tracks.Count);
        for (var t = 0; t < withoutRunningStatus.Tracks.Count; t++)
        {
            var expected = withoutRunningStatus.Tracks[t].Events;
            var actual = withRunningStatus.Tracks[t].Events;
            Assert.Equal(expected.Count, actual.Count);
            for (var e = 0; e < expected.Count; e++)
            {
                Assert.True(expected[e].ContentEquals(actual[e]), $"seed {seed}, track {t}, event {e}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Write_IsDeterministic_AndStableAfterOneReadWrite(int seed)
    {
        var song = RandomSong(new Random(seed));

        var first = SmfWriter.ToBytes(song.ToFile());
        var again = SmfWriter.ToBytes(song.ToFile());
        Assert.True(first.AsSpan().SequenceEqual(again), $"seed {seed}: two writes differ");

        var normalised = SmfWriter.ToBytes(SmfReader.Read(first));
        Assert.True(first.AsSpan().SequenceEqual(normalised), $"seed {seed}: write after read differs");
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Format0_Conversion_PreservesNotes(int seed)
    {
        var song = RandomSong(new Random(seed));

        var format0 = SmfReader.Read(SmfWriter.ToBytes(song.ToFile(0)));
        var back = SongModel.FromFile(format0);

        Assert.Equal(0, format0.Format);
        Assert.Equal(NoteKeys(song).Count, NoteKeys(back).Count);
        Assert.Equal(NoteKeys(song), NoteKeys(back));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Merge_SongWithItself_IsCleanAndEqual(int seed)
    {
        var song = RandomSong(new Random(seed));

        var result = _merger.Merge(song, song, song);

        Assert.False(result.HasConflicts, $"seed {seed}");
        Assert.True(MidiDiff.Compare(result.Merged, song).IsEmpty, $"seed {seed}");
    }

    private static List<(long Tick, int Channel, int Pitch, long Duration)> NoteKeys(SongModel song) =>
        song.Tracks.SelectMany(t => t.Items)
            .Where(i => i.Kind == ItemKind.Note)
            .Select(i => (i.Tick, i.Channel, Pitch: i.Key, i.Duration))
            .OrderBy(n => n.Tick)
            .ThenBy(n => n.Channel)
            .ThenBy(n => n.Pitch)
            .ThenBy(n => n.Duration)
            .ToList();

    private static SongModel RandomSong(Random rng)
    {
        var trackCount = rng.Next(1, 5);
        var placedNotes = new List<MidiItem>();
        var trackItems = new List<List<MidiItem>>();
        var trackNames = new List<string?>();
        for (var t = 0; t < trackCount; t++)
        {
            var items = new List<MidiItem>();
            var itemCount = rng.Next(0, 61);
            for (var n = 0; n < itemCount; n++)
            {
                var channel = rng.Next(0, 16);
                var tick = rng.Next(0, MaxTick + 1);
                switch (rng.Next(3))
                {
                    case 0:
                        var pitch = rng.Next(0, 128);
                        var duration = rng.Next(1, 961);
                        var candidate = N(tick, pitch, duration, rng.Next(1, 128), channel);
                        // Overlapping notes with the same channel and pitch cannot be told apart by their on/off events,
                        // so the file form does not determine which note-off closes which note-on.
                        if (!placedNotes.Any(o => o.Channel == channel && o.Key == pitch && o.Tick < candidate.EndTick && candidate.Tick < o.EndTick))
                        {
                            placedNotes.Add(candidate);
                            items.Add(candidate);
                        }

                        break;
                    case 1:
                        items.Add(Cc(tick, rng.Next(0, 128), rng.Next(0, 128), channel));
                        break;
                    default:
                        items.Add(new MidiItem(ItemKind.ProgramChange, tick, channel, rng.Next(0, 128), 0));
                        break;
                }
            }

            trackItems.Add(items);
            trackNames.Add(rng.Next(3) == 0 ? null : $"Track{t}");
        }

        var conductor = new List<MidiItem>();
        foreach (var tick in DistinctTicks(rng, rng.Next(0, 4)))
        {
            conductor.Add(MidiItem.Tempo(tick, rng.Next(200_000, 1_000_001)));
        }

        foreach (var tick in DistinctTicks(rng, rng.Next(0, 3)))
        {
            conductor.Add(MidiItem.TimeSignature(tick, rng.Next(1, 13), rng.Next(0, 6), rng.Next(1, 97), rng.Next(1, 33)));
        }

        // Every track ends at the song-wide last tick, so the round trip keeps each track's end-of-track position.
        var songEnd = trackItems.SelectMany(items => items).Concat(conductor).Select(i => i.EndTick).DefaultIfEmpty(0).Max();
        var tracks = new List<TrackModel>();
        for (var t = 0; t < trackCount; t++)
        {
            var name = trackNames[t];
            var others = name is null ? Array.Empty<MidiEvent>() : [MidiEvent.TrackName(0, name)];
            tracks.Add(new TrackModel(name, trackItems[t], others, songEnd));
        }

        return new SongModel(1, Ppq, conductor, tracks);
    }

    private static List<long> DistinctTicks(Random rng, int count)
    {
        var ticks = new HashSet<long>();
        while (ticks.Count < count)
        {
            ticks.Add(rng.Next(0, MaxTick + 1));
        }

        return ticks.ToList();
    }
}
