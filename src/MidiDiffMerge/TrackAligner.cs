namespace MidiDiffMerge;

/// <summary>
/// A pair of track indices; either side may be missing (track added or removed).
/// </summary>
public readonly record struct TrackPair(int? Left, int? Right);

/// <summary>
/// Aligns the tracks of two songs: first by unique track name, then by primary channel among unnamed tracks,
/// then remaining channel-less unnamed tracks in order.
/// </summary>
public static class TrackAligner
{
    public static IReadOnlyList<TrackPair> Align(IReadOnlyList<TrackModel> left, IReadOnlyList<TrackModel> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var match = new int?[left.Count];
        var taken = new bool[right.Count];

        var rightNames = right.Select((t, i) => (t.Name, i))
            .Where(x => !string.IsNullOrEmpty(x.Name))
            .GroupBy(x => x.Name!, StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().i, StringComparer.Ordinal);
        var leftNameCounts = left.Where(t => !string.IsNullOrEmpty(t.Name))
            .GroupBy(t => t.Name!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        for (var i = 0; i < left.Count; i++)
        {
            var name = left[i].Name;
            if (!string.IsNullOrEmpty(name) && leftNameCounts[name] == 1 && rightNames.TryGetValue(name, out var j))
            {
                match[i] = j;
                taken[j] = true;
            }
        }

        // Duplicate or missing names: fall back to channel, then order.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < left.Count; i++)
            {
                if (match[i] is not null)
                {
                    continue;
                }

                var channel = left[i].PrimaryChannel;
                for (var j = 0; j < right.Count; j++)
                {
                    if (taken[j] || !SameNameOrBothUnnamed(left[i], right[j]))
                    {
                        continue;
                    }

                    var ok = pass == 0 ? channel >= 0 && right[j].PrimaryChannel == channel : channel < 0 && right[j].PrimaryChannel < 0;
                    if (ok)
                    {
                        match[i] = j;
                        taken[j] = true;
                        break;
                    }
                }
            }
        }

        var pairs = new List<TrackPair>();
        var nextRight = 0;
        for (var i = 0; i < left.Count; i++)
        {
            if (match[i] is int j)
            {
                while (nextRight < j)
                {
                    if (!taken[nextRight])
                    {
                        pairs.Add(new TrackPair(null, nextRight));
                        taken[nextRight] = true;
                    }

                    nextRight++;
                }
            }

            pairs.Add(new TrackPair(i, match[i]));
        }

        for (var j = 0; j < right.Count; j++)
        {
            if (!taken[j])
            {
                pairs.Add(new TrackPair(null, j));
            }
        }

        return pairs;
    }

    private static bool SameNameOrBothUnnamed(TrackModel a, TrackModel b) =>
        string.Equals(a.Name ?? string.Empty, b.Name ?? string.Empty, StringComparison.Ordinal);
}
