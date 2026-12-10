namespace MidiDiffMerge;

/// <summary>
/// Longest-common-subsequence alignment of two time-ordered item lists by identity
/// (kind, channel, key and onset within tolerance).
/// </summary>
public static class ItemAligner
{
    /// <summary>
    /// Returns, for every index in <paramref name="a"/>, the matched index in <paramref name="b"/> or -1.
    /// </summary>
    public static int[] Align(IReadOnlyList<MidiItem> a, IReadOnlyList<MidiItem> b, DiffOptions options)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(options);
        var map = new int[a.Count];
        Array.Fill(map, -1);

        var prefix = 0;
        while (prefix < a.Count && prefix < b.Count && options.SameIdentity(a[prefix], b[prefix]))
        {
            map[prefix] = prefix;
            prefix++;
        }

        var suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix &&
               options.SameIdentity(a[a.Count - 1 - suffix], b[b.Count - 1 - suffix]))
        {
            map[a.Count - 1 - suffix] = b.Count - 1 - suffix;
            suffix++;
        }

        var n = a.Count - prefix - suffix;
        var m = b.Count - prefix - suffix;
        if (n == 0 || m == 0)
        {
            return map;
        }

        // Classic O(n*m) LCS table on the middle section.
        var table = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                table[i, j] = options.SameIdentity(a[prefix + i], b[prefix + j])
                    ? table[i + 1, j + 1] + 1
                    : Math.Max(table[i + 1, j], table[i, j + 1]);
            }
        }

        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (options.SameIdentity(a[prefix + x], b[prefix + y]) && table[x, y] == table[x + 1, y + 1] + 1)
            {
                map[prefix + x] = prefix + y;
                x++;
                y++;
            }
            else if (table[x + 1, y] >= table[x, y + 1])
            {
                x++;
            }
            else
            {
                y++;
            }
        }

        return map;
    }

    /// <summary>
    /// Extends an alignment with moves: an unmatched item of <paramref name="a"/> is paired with the nearest unmatched
    /// item of <paramref name="b"/> that has the same kind, channel and key and an onset within
    /// <see cref="DiffOptions.MoveWindow"/> (after snapping). Each item takes part in at most one pair.
    /// Returns <paramref name="map"/> unchanged when move detection is disabled.
    /// </summary>
    public static int[] PairMoves(IReadOnlyList<MidiItem> a, IReadOnlyList<MidiItem> b, int[] map, DiffOptions options)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MoveWindow <= 0)
        {
            return map;
        }

        var result = (int[])map.Clone();
        var free = Unmatched(map, b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            if (result[i] >= 0)
            {
                continue;
            }

            var best = -1;
            var bestDistance = long.MaxValue;
            foreach (var j in free)
            {
                var distance = Math.Abs(options.Snap(a[i].Tick) - options.Snap(b[j].Tick));
                if (distance <= options.MoveWindow && distance < bestDistance && IsSameSlot(a[i], b[j]))
                {
                    best = j;
                    bestDistance = distance;
                }
            }

            if (best >= 0)
            {
                result[i] = best;
                free.Remove(best);
            }
        }

        return result;
    }

    private static bool IsSameSlot(MidiItem a, MidiItem b) => a.Kind == b.Kind && a.Channel == b.Channel && a.Key == b.Key;

    /// <summary>
    /// Indices of <paramref name="b"/> that are not the target of any match.
    /// </summary>
    public static List<int> Unmatched(int[] map, int countB)
    {
        var used = new bool[countB];
        foreach (var j in map)
        {
            if (j >= 0)
            {
                used[j] = true;
            }
        }

        return Enumerable.Range(0, countB).Where(j => !used[j]).ToList();
    }
}
