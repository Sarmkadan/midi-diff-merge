namespace MidiDiffMerge;

/// <summary>
/// A region where ours and theirs changed the same content differently.
/// The merged output keeps the ours side for every conflict region.
/// </summary>
public sealed record ConflictRegion(
    string Track,
    long StartTick,
    long EndTick,
    string Description,
    IReadOnlyList<MidiItem> Base,
    IReadOnlyList<MidiItem> Ours,
    IReadOnlyList<MidiItem> Theirs);

public sealed record MergeResult(SongModel Merged, IReadOnlyList<ConflictRegion> Conflicts)
{
    public bool HasConflicts => Conflicts.Count > 0;
}

/// <summary>
/// Three-way merge of songs at the semantic item level. Non-overlapping edits from both sides are combined;
/// the same slot edited differently on both sides becomes a conflict region.
/// </summary>
public sealed class ThreeWayMerger
{
    private readonly DiffOptions _options;

    public ThreeWayMerger(DiffOptions? options = null)
    {
        _options = options ?? DiffOptions.Exact;
    }

    public MergeResult Merge(SongModel baseSong, SongModel ours, SongModel theirs)
    {
        ArgumentNullException.ThrowIfNull(baseSong);
        ArgumentNullException.ThrowIfNull(ours);
        ArgumentNullException.ThrowIfNull(theirs);
        if (baseSong.Division != ours.Division || baseSong.Division != theirs.Division)
        {
            throw new InvalidOperationException(
                $"Cannot merge files with different divisions (base {baseSong.Division}, ours {ours.Division}, theirs {theirs.Division}).");
        }

        var conflicts = new List<ConflictRegion>();
        var conductor = MergeItems(MidiDiff.TempoMapLabel, baseSong.Conductor, ours.Conductor, theirs.Conductor, conflicts);

        var triples = BuildTriples(baseSong.Tracks, ours.Tracks, theirs.Tracks);
        var merged = new List<TrackModel>();
        foreach (var (b, o, t) in triples)
        {
            var bt = b is int bi ? baseSong.Tracks[bi] : null;
            var ot = o is int oi ? ours.Tracks[oi] : null;
            var tt = t is int ti ? theirs.Tracks[ti] : null;
            var label = ot?.Label(o!.Value) ?? tt?.Label(t!.Value) ?? bt!.Label(b!.Value);
            var result = MergeTrack(label, bt, ot, tt, conflicts);
            if (result is not null)
            {
                merged.Add(result);
                ReportOverlaps(label, result.Items, conflicts);
            }
        }

        var song = new SongModel(ours.Format, ours.Division, conductor, merged);
        return new MergeResult(song, conflicts);
    }

    private static List<(int? Base, int? Ours, int? Theirs)> BuildTriples(
        IReadOnlyList<TrackModel> baseTracks, IReadOnlyList<TrackModel> ours, IReadOnlyList<TrackModel> theirs)
    {
        var bo = TrackAligner.Align(baseTracks, ours);
        var bt = TrackAligner.Align(baseTracks, theirs);
        var oursOf = new int?[baseTracks.Count];
        var theirsOf = new int?[baseTracks.Count];
        foreach (var p in bo.Where(p => p.Left is not null))
        {
            oursOf[p.Left!.Value] = p.Right;
        }

        foreach (var p in bt.Where(p => p.Left is not null))
        {
            theirsOf[p.Left!.Value] = p.Right;
        }

        var triples = new List<(int? Base, int? Ours, int? Theirs)>();
        for (var i = 0; i < baseTracks.Count; i++)
        {
            triples.Add((i, oursOf[i], theirsOf[i]));
        }

        var oursAdded = bo.Where(p => p.Left is null).Select(p => p.Right!.Value).ToList();
        var theirsAdded = bt.Where(p => p.Left is null).Select(p => p.Right!.Value).ToList();
        var added = TrackAligner.Align(oursAdded.Select(i => ours[i]).ToList(), theirsAdded.Select(i => theirs[i]).ToList());
        foreach (var p in added)
        {
            triples.Add((null, p.Left is int l ? oursAdded[l] : null, p.Right is int r ? theirsAdded[r] : null));
        }

        // Keep the ours track order; tracks only present elsewhere keep their relative position at the end.
        return triples
            .Select((x, i) => (x, i))
            .OrderBy(e => e.x.Ours ?? int.MaxValue)
            .ThenBy(e => e.i)
            .Select(e => e.x)
            .ToList();
    }

    private TrackModel? MergeTrack(string label, TrackModel? b, TrackModel? o, TrackModel? t, List<ConflictRegion> conflicts)
    {
        if (o is null && t is null)
        {
            return null;
        }

        if (b is not null && (o is null || t is null))
        {
            var survivor = (o ?? t)!;
            if (MidiDiff.TrackUnchanged(b, survivor, _options))
            {
                return null;
            }

            var deletedIn = o is null ? "ours" : "theirs";
            var modifiedIn = o is null ? "theirs" : "ours";
            conflicts.Add(new ConflictRegion(
                label, 0, survivor.EndTick,
                $"track deleted in {deletedIn} but modified in {modifiedIn}; keeping the modified track",
                b.Items, o?.Items ?? [], t?.Items ?? []));
            return survivor;
        }

        if (o is null || t is null)
        {
            return o ?? t;
        }

        b ??= TrackModel.Empty;
        var items = MergeItems(label, b.Items, o.Items, t.Items, conflicts);
        IReadOnlyList<MidiEvent> others;
        if (MidiDiff.OthersEqual(o.Others, b.Others))
        {
            others = t.Others;
        }
        else if (MidiDiff.OthersEqual(t.Others, b.Others) || MidiDiff.OthersEqual(o.Others, t.Others))
        {
            others = o.Others;
        }
        else
        {
            others = o.Others;
            conflicts.Add(new ConflictRegion(label, 0, Math.Max(o.EndTick, t.EndTick),
                "meta, sysex or controller-curve events changed on both sides; keeping ours", [], [], []));
        }

        var end = o.EndTick == b.EndTick ? t.EndTick : o.EndTick;
        var name = string.Equals(o.Name, b.Name, StringComparison.Ordinal) ? t.Name : o.Name;
        return new TrackModel(name, items, others, end);
    }

    private List<MidiItem> MergeItems(
        string label, IReadOnlyList<MidiItem> b, IReadOnlyList<MidiItem> o, IReadOnlyList<MidiItem> t, List<ConflictRegion> conflicts)
    {
        var bo = ItemAligner.PairMoves(b, o, ItemAligner.Align(b, o, _options), _options);
        var bt = ItemAligner.PairMoves(b, t, ItemAligner.Align(b, t, _options), _options);
        var result = new List<MidiItem>();
        var local = new List<ConflictRegion>();

        for (var i = 0; i < b.Count; i++)
        {
            var oursItem = bo[i] >= 0 ? o[bo[i]] : null;
            var theirsItem = bt[i] >= 0 ? t[bt[i]] : null;
            var oursSame = oursItem is not null && _options.Equivalent(b[i], oursItem);
            var theirsSame = theirsItem is not null && _options.Equivalent(b[i], theirsItem);

            if (oursSame)
            {
                if (theirsItem is not null)
                {
                    result.Add(theirsSame ? oursItem! : theirsItem);
                }
            }
            else if (theirsSame)
            {
                if (oursItem is not null)
                {
                    result.Add(oursItem);
                }
            }
            else if (oursItem is null && theirsItem is null)
            {
                // Removed on both sides.
            }
            else if (oursItem is not null && theirsItem is not null && _options.Equivalent(oursItem, theirsItem))
            {
                result.Add(oursItem);
            }
            else
            {
                if (oursItem is not null)
                {
                    result.Add(oursItem);
                }

                local.Add(Conflict(label, Describe(b[i], oursItem, theirsItem), [b[i]], oursItem, theirsItem));
            }
        }

        var oursAdded = ItemAligner.Unmatched(bo, o.Count).Select(j => o[j]).ToList();
        var theirsAdded = ItemAligner.Unmatched(bt, t.Count).Select(j => t[j]).ToList();
        var ot = ItemAligner.Align(oursAdded, theirsAdded, _options);
        for (var i = 0; i < oursAdded.Count; i++)
        {
            result.Add(oursAdded[i]);
            if (ot[i] >= 0 && !_options.Equivalent(oursAdded[i], theirsAdded[ot[i]]))
            {
                local.Add(Conflict(label, $"{Name(oursAdded[i])} added on both sides with different values", [], oursAdded[i], theirsAdded[ot[i]]));
            }
        }

        foreach (var j in ItemAligner.Unmatched(ot, theirsAdded.Count))
        {
            result.Add(theirsAdded[j]);
        }

        result.Sort(MidiItem.Order);
        conflicts.AddRange(Coalesce(local));
        return result;
    }

    /// <summary>
    /// Reports every pair of same-channel, same-pitch notes whose sounding intervals overlap in the merged result.
    /// The overlapping notes are listed in <see cref="ConflictRegion.Ours"/>.
    /// </summary>
    private static void ReportOverlaps(string label, IReadOnlyList<MidiItem> items, List<ConflictRegion> conflicts)
    {
        var regions = new List<ConflictRegion>();
        foreach (var lane in items.Where(i => i.Kind == ItemKind.Note).GroupBy(i => (i.Channel, i.Key)))
        {
            // The note that ends latest so far covers every earlier note, so checking against it finds every overlap.
            MidiItem? reaching = null;
            foreach (var note in lane.OrderBy(i => i.Tick).ThenBy(i => i.EndTick))
            {
                if (reaching is not null && note.Tick < reaching.EndTick)
                {
                    regions.Add(new ConflictRegion(label, reaching.Tick, Math.Max(reaching.EndTick, note.EndTick),
                        $"note {NoteModel.PitchName(note.Key)} overlaps another note of the same pitch on channel {note.Channel + 1}",
                        [], [reaching, note], []));
                }

                if (reaching is null || note.EndTick > reaching.EndTick)
                {
                    reaching = note;
                }
            }
        }

        conflicts.AddRange(Coalesce(regions));
    }

    private static ConflictRegion Conflict(string label, string description, IReadOnlyList<MidiItem> b, MidiItem? o, MidiItem? t)
    {
        var all = b.Concat(o is null ? [] : [o]).Concat(t is null ? [] : [t]).ToList();
        return new ConflictRegion(label, all.Min(x => x.Tick), all.Max(x => x.EndTick), description, b,
            o is null ? [] : [o], t is null ? [] : [t]);
    }

    private static IEnumerable<ConflictRegion> Coalesce(List<ConflictRegion> regions)
    {
        ConflictRegion? current = null;
        foreach (var r in regions.OrderBy(r => r.StartTick))
        {
            if (current is not null && r.StartTick <= current.EndTick)
            {
                current = current with
                {
                    EndTick = Math.Max(current.EndTick, r.EndTick),
                    Description = current.Description + "; " + r.Description,
                    Base = [.. current.Base, .. r.Base],
                    Ours = [.. current.Ours, .. r.Ours],
                    Theirs = [.. current.Theirs, .. r.Theirs],
                };
            }
            else
            {
                if (current is not null)
                {
                    yield return current;
                }

                current = r;
            }
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    private static string Describe(MidiItem b, MidiItem? o, MidiItem? t)
    {
        var what = Name(b);
        if (o is null)
        {
            return $"{what} removed in ours but changed in theirs";
        }

        return t is null ? $"{what} changed in ours but removed in theirs" : $"{what} changed differently on both sides";
    }

    private static string Name(MidiItem item) => item.Kind switch
    {
        ItemKind.Note => "note " + NoteModel.PitchName(item.Key),
        ItemKind.ControlChange => "CC " + item.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ItemKind.ProgramChange => "program change",
        ItemKind.Tempo => "tempo",
        _ => "time signature",
    };
}
