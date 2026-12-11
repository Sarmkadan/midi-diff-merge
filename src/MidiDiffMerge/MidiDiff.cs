namespace MidiDiffMerge;

public enum ChangeKind
{
    Added,
    Removed,
    Changed,
}

public sealed record ItemChange(ChangeKind Kind, MidiItem? Before, MidiItem? After)
{
    public long Tick => (After ?? Before)!.Tick;
}

public enum TrackStatus
{
    Modified,
    Added,
    Removed,
}

/// <summary>
/// Changes inside one aligned track pair. <see cref="OthersChanged"/> reports differences in
/// non-modelled events (meta text, sysex, pitch bend and so on). <see cref="EndChanged"/> reports a move of the
/// end-of-track marker, which changes the loop length without touching any item.
/// </summary>
public sealed record TrackDiff(string Label, TrackStatus Status, int? LeftIndex, int? RightIndex, IReadOnlyList<ItemChange> Changes, bool OthersChanged, bool EndChanged = false)
{
    public bool IsEmpty => Status == TrackStatus.Modified && Changes.Count == 0 && !OthersChanged && !EndChanged;
}

public sealed record SongDiff(SongModel Left, SongModel Right, TrackDiff TempoMap, IReadOnlyList<TrackDiff> Tracks)
{
    public bool HeaderChanged => Left.Format != Right.Format || Left.Division != Right.Division;

    public bool IsEmpty => !HeaderChanged && TempoMap.IsEmpty && Tracks.All(t => t.IsEmpty);
}

/// <summary>
/// Semantic diff of two songs: aligns tracks, then diffs items per track with LCS on onset and key.
/// </summary>
public static class MidiDiff
{
    public const string TempoMapLabel = "(tempo map)";

    public static SongDiff Compare(SongModel left, SongModel right, DiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        options ??= DiffOptions.Exact;
        var tempo = new TrackDiff(TempoMapLabel, TrackStatus.Modified, null, null, DiffItems(left.Conductor, right.Conductor, options), false);
        var tracks = new List<TrackDiff>();
        foreach (var pair in TrackAligner.Align(left.Tracks, right.Tracks))
        {
            var l = pair.Left is int li ? left.Tracks[li] : null;
            var r = pair.Right is int ri ? right.Tracks[ri] : null;
            var label = l?.Label(pair.Left!.Value) ?? r!.Label(pair.Right!.Value);
            var status = l is null ? TrackStatus.Added : r is null ? TrackStatus.Removed : TrackStatus.Modified;
            var changes = DiffItems(l?.Items ?? [], r?.Items ?? [], options);
            var others = !OthersEqual(l?.Others ?? [], r?.Others ?? []);
            var endChanged = status == TrackStatus.Modified && EndGap(l!) != EndGap(r!);
            tracks.Add(new TrackDiff(label, status, pair.Left, pair.Right, changes, others, endChanged));
        }

        return new SongDiff(left, right, tempo, tracks);
    }

    public static IReadOnlyList<ItemChange> DiffItems(IReadOnlyList<MidiItem> left, IReadOnlyList<MidiItem> right, DiffOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var map = ItemAligner.PairMoves(left, right, ItemAligner.Align(left, right, options), options);
        var changes = new List<ItemChange>();
        for (var i = 0; i < left.Count; i++)
        {
            if (map[i] < 0)
            {
                changes.Add(new ItemChange(ChangeKind.Removed, left[i], null));
            }
            else if (!options.Equivalent(left[i], right[map[i]]))
            {
                changes.Add(new ItemChange(ChangeKind.Changed, left[i], right[map[i]]));
            }
        }

        foreach (var j in ItemAligner.Unmatched(map, right.Count))
        {
            changes.Add(new ItemChange(ChangeKind.Added, null, right[j]));
        }

        return changes.OrderBy(c => c.Tick).ThenBy(c => c.Kind).ToList();
    }

    public static bool OthersEqual(IReadOnlyList<MidiEvent> a, IReadOnlyList<MidiEvent> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.ContentEquals(p.Second));

    public static bool TrackUnchanged(TrackModel a, TrackModel b, DiffOptions options) =>
        DiffItems(a.Items, b.Items, options).Count == 0 && OthersEqual(a.Others, b.Others) && EndGap(a) == EndGap(b);

    /// <summary>
    /// How far the end-of-track marker sits past the last item. Editing an item also moves the marker when it was the
    /// last event, so only this gap shows a marker that was moved by itself.
    /// </summary>
    private static long EndGap(TrackModel track) => track.EndTick - track.Items.Select(i => i.EndTick).DefaultIfEmpty(0).Max();
}
