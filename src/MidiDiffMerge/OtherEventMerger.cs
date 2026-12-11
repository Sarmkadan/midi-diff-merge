namespace MidiDiffMerge;

/// <summary>
/// Event-level three-way merge for the non-item events of a track (track name, markers, lyrics, key signatures,
/// sysex, pitch bend and controller curves). Each side is aligned to the base with <see cref="MidiEvent.ContentEquals"/>,
/// so an event whose tick or data changed counts as removed and re-inserted.
/// </summary>
internal static class OtherEventMerger
{
    private const long MaxMiddleCells = 4_000L * 4_000L;

    /// <summary>
    /// A disagreement over events between StartTick and EndTick (inclusive); the merged output keeps ours.
    /// </summary>
    internal sealed record OtherConflict(long StartTick, long EndTick, string Description);

    private readonly record struct Slot(long Tick, MidiEventKind Kind, byte Status, byte MetaType, byte Discriminator);

    /// <summary>
    /// Merges the events of one track. A base event that theirs removed or changed is dropped from ours when ours kept
    /// it unchanged. Events only theirs inserted are added in tick order, after ours at the same tick, unless ours already
    /// holds an identical event. Conflicts are reported when both sides changed the same base event differently, or
    /// inserted different singleton meta events (track name, key signature, ...) at the same tick; ours is kept.
    /// When an alignment would exceed 4,000 x 4,000 middle cells, the whole block is treated as all-or-nothing.
    /// </summary>
    internal static (List<MidiEvent> Merged, List<OtherConflict> Conflicts) Merge(
        IReadOnlyList<MidiEvent> b, IReadOnlyList<MidiEvent> o, IReadOnlyList<MidiEvent> t)
    {
        var oMatch = Align(b, o);
        var tMatch = Align(b, t);
        if (oMatch is null || tMatch is null)
        {
            return AllOrNothing(b, o, t);
        }

        var oMatched = new bool[o.Count];
        var tMatched = new bool[t.Count];
        foreach (var j in oMatch.Where(j => j >= 0))
        {
            oMatched[j] = true;
        }

        foreach (var j in tMatch.Where(j => j >= 0))
        {
            tMatched[j] = true;
        }

        var oInserted = Unmatched(oMatched);
        var tInserted = Unmatched(tMatched);
        var oBySlot = BySlot(o, oInserted);
        var tBySlot = BySlot(t, tInserted);
        var oClaimed = new bool[o.Count];
        var tClaimed = new bool[t.Count];
        var removed = new bool[o.Count];
        var conflicts = new List<OtherConflict>();

        for (var i = 0; i < b.Count; i++)
        {
            if (tMatch[i] >= 0)
            {
                continue;
            }

            if (oMatch[i] >= 0)
            {
                // Ours kept the base event unchanged, so theirs' removal or replacement wins.
                removed[oMatch[i]] = true;
                continue;
            }

            var oRep = TakeReplacement(oBySlot, oClaimed, b[i]);
            var tRep = TakeReplacement(tBySlot, tClaimed, b[i]);
            if (oRep is null && tRep is null)
            {
                continue;
            }

            var what = Describe(b[i]);
            if (oRep is not null && tRep is not null)
            {
                if (!o[oRep.Value].ContentEquals(t[tRep.Value]))
                {
                    conflicts.Add(Conflict($"{what} changed differently on both sides; keeping ours", b[i], o[oRep.Value], t[tRep.Value]));
                }
            }
            else if (oRep is not null)
            {
                conflicts.Add(Conflict($"{what} deleted in theirs but changed in ours; keeping ours", b[i], o[oRep.Value]));
            }
            else
            {
                conflicts.Add(Conflict($"{what} deleted in ours but changed in theirs; keeping ours", b[i], t[tRep!.Value]));
            }
        }

        var kept = new List<MidiEvent>(o.Count);
        var keptByTick = new Dictionary<long, List<MidiEvent>>();
        for (var j = 0; j < o.Count; j++)
        {
            if (removed[j])
            {
                continue;
            }

            kept.Add(o[j]);
            if (!keptByTick.TryGetValue(o[j].Tick, out var same))
            {
                same = [];
                keptByTick[o[j].Tick] = same;
            }

            same.Add(o[j]);
        }

        var oursInsertedSingletons = oInserted.Select(j => o[j]).Where(e => SingletonName(e) is not null).ToList();
        var additions = new List<MidiEvent>();
        for (var j = 0; j < t.Count; j++)
        {
            if (tMatched[j] || tClaimed[j])
            {
                continue;
            }

            var e = t[j];
            if (keptByTick.TryGetValue(e.Tick, out var same) && same.Any(x => x.ContentEquals(e)))
            {
                continue;
            }

            var singleton = SingletonName(e);
            var clash = singleton is null
                ? null
                : oursInsertedSingletons.FirstOrDefault(x => x.Tick == e.Tick && x.IsMeta(e.MetaType));
            if (clash is not null)
            {
                conflicts.Add(Conflict($"{singleton} changed differently on both sides; keeping ours", clash, e));
                continue;
            }

            additions.Add(e);
        }

        var merged = new List<MidiEvent>(kept.Count + additions.Count);
        var k = 0;
        foreach (var add in additions.OrderBy(e => e.Tick))
        {
            while (k < kept.Count && kept[k].Tick <= add.Tick)
            {
                merged.Add(kept[k++]);
            }

            merged.Add(add);
        }

        while (k < kept.Count)
        {
            merged.Add(kept[k++]);
        }

        return (merged, conflicts);
    }

    private static (List<MidiEvent> Merged, List<OtherConflict> Conflicts) AllOrNothing(
        IReadOnlyList<MidiEvent> b, IReadOnlyList<MidiEvent> o, IReadOnlyList<MidiEvent> t)
    {
        if (MidiDiff.OthersEqual(o, b))
        {
            return (t.ToList(), new List<OtherConflict>());
        }

        if (MidiDiff.OthersEqual(t, b) || MidiDiff.OthersEqual(o, t))
        {
            return (o.ToList(), new List<OtherConflict>());
        }

        var end = o.Concat(t).Select(e => e.Tick).DefaultIfEmpty(0).Max();
        return (o.ToList(), new List<OtherConflict>
        {
            new(0, end, "meta, sysex or controller-curve events changed on both sides; keeping ours"),
        });
    }

    /// <summary>
    /// Longest-common-subsequence alignment of <paramref name="a"/> to <paramref name="b"/>. Returns, for each index of
    /// <paramref name="a"/>, the matched index in <paramref name="b"/> or -1; null when the middle part after trimming
    /// common prefix and suffix exceeds <see cref="MaxMiddleCells"/>.
    /// </summary>
    private static int[]? Align(IReadOnlyList<MidiEvent> a, IReadOnlyList<MidiEvent> b)
    {
        var match = new int[a.Count];
        Array.Fill(match, -1);

        var prefix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix].ContentEquals(b[prefix]))
        {
            match[prefix] = prefix;
            prefix++;
        }

        var suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix
               && a[a.Count - 1 - suffix].ContentEquals(b[b.Count - 1 - suffix]))
        {
            match[a.Count - 1 - suffix] = b.Count - 1 - suffix;
            suffix++;
        }

        var n = a.Count - prefix - suffix;
        var m = b.Count - prefix - suffix;
        if ((long)n * m > MaxMiddleCells)
        {
            return null;
        }

        if (n == 0 || m == 0)
        {
            return match;
        }

        // lengths[i * width + j] is the LCS length of the middle parts a[i..] and b[j..]. Lengths are at most
        // min(n, m) <= 4,000, so ushort cells are enough.
        var width = m + 1;
        var lengths = new ushort[(n + 1) * width];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                lengths[i * width + j] = a[prefix + i].ContentEquals(b[prefix + j])
                    ? (ushort)(lengths[(i + 1) * width + j + 1] + 1)
                    : Math.Max(lengths[(i + 1) * width + j], lengths[i * width + j + 1]);
            }
        }

        var x = 0;
        var y = 0;
        while (x < n && y < m)
        {
            if (a[prefix + x].ContentEquals(b[prefix + y]))
            {
                match[prefix + x] = prefix + y;
                x++;
                y++;
            }
            else if (lengths[(x + 1) * width + y] >= lengths[x * width + y + 1])
            {
                x++;
            }
            else
            {
                y++;
            }
        }

        return match;
    }

    private static List<int> Unmatched(bool[] matched)
    {
        var result = new List<int>();
        for (var i = 0; i < matched.Length; i++)
        {
            if (!matched[i])
            {
                result.Add(i);
            }
        }

        return result;
    }

    private static Dictionary<Slot, List<int>> BySlot(IReadOnlyList<MidiEvent> events, List<int> indices)
    {
        var result = new Dictionary<Slot, List<int>>();
        foreach (var i in indices)
        {
            var slot = SlotOf(events[i]);
            if (!result.TryGetValue(slot, out var list))
            {
                list = [];
                result[slot] = list;
            }

            list.Add(i);
        }

        return result;
    }

    /// <summary>
    /// Index of an unclaimed inserted event in the same slot as <paramref name="baseEvent"/>, claimed on return.
    /// </summary>
    private static int? TakeReplacement(Dictionary<Slot, List<int>> bySlot, bool[] claimed, MidiEvent baseEvent)
    {
        if (!bySlot.TryGetValue(SlotOf(baseEvent), out var candidates))
        {
            return null;
        }

        foreach (var j in candidates)
        {
            if (!claimed[j])
            {
                claimed[j] = true;
                return j;
            }
        }

        return null;
    }

    /// <summary>
    /// Position an event occupies: tick, kind, status and meta type, plus the controller number for control
    /// changes and polyphonic aftertouch, so two events in the same slot are competing versions of one thing.
    /// </summary>
    private static Slot SlotOf(MidiEvent e) => new(
        e.Tick,
        e.Kind,
        e.Status,
        e.MetaType,
        e.Kind == MidiEventKind.Channel && e.Command is (0xA0 or 0xB0) && e.Data.Length > 0 ? e.Data[0] : (byte)0);

    private static OtherConflict Conflict(string description, params MidiEvent[] events) => new(
        events.Min(e => e.Tick),
        events.Max(e => e.Tick),
        description);

    private static string? SingletonName(MidiEvent e) => e.Kind != MidiEventKind.Meta ? null : e.MetaType switch
    {
        MidiEvent.MetaTrackName => "track name",
        0x04 => "instrument name",
        0x59 => "key signature",
        0x54 => "SMPTE offset",
        0x20 => "channel prefix",
        0x21 => "port",
        _ => null,
    };

    private static string Describe(MidiEvent e) => SingletonName(e) ?? (e.Kind switch
    {
        MidiEventKind.Meta => e.MetaType == 0x06 ? "marker" : "meta event",
        MidiEventKind.Sysex => "sysex event",
        _ => e.Command == 0xE0 ? "pitch bend" : "controller event",
    });
}
