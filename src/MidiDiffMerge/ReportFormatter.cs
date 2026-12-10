using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MidiDiffMerge;

/// <summary>
/// Renders diffs, merge conflicts and canonical text dumps (used as git textconv output).
/// </summary>
public static class ReportFormatter
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public static string Describe(MidiItem item, TempoMap map)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(map);
        var ic = CultureInfo.InvariantCulture;
        return item.Kind switch
        {
            ItemKind.Note => string.Create(ic,
                $"note {NoteModel.PitchName(item.Key)} vel {item.Value} len {map.FormatLength(item.Tick, item.Duration)} ({item.Duration}t) ch{item.Channel + 1}"),
            ItemKind.ControlChange => string.Create(ic, $"cc {item.Key} = {item.Value} ch{item.Channel + 1}"),
            ItemKind.ProgramChange => string.Create(ic, $"program {item.Key} ch{item.Channel + 1}"),
            ItemKind.Tempo => string.Create(ic, $"tempo {60_000_000.0 / item.Value:0.##} bpm ({item.Value} us/qn)"),
            _ => string.Create(ic, $"time signature {item.Numerator}/{item.Denominator}"),
        };
    }

    public static string FormatText(SongDiff diff, string leftName = "a", string rightName = "b")
    {
        ArgumentNullException.ThrowIfNull(diff);
        var sb = new StringBuilder();
        sb.Append("--- ").Append(leftName).Append('\n');
        sb.Append("+++ ").Append(rightName).Append('\n');
        if (diff.IsEmpty)
        {
            sb.Append("no semantic differences\n");
            return sb.ToString();
        }

        if (diff.HeaderChanged)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"header: format {diff.Left.Format} -> {diff.Right.Format}, division {diff.Left.Division} -> {diff.Right.Division}\n");
        }

        foreach (var track in new[] { diff.TempoMap }.Concat(diff.Tracks).Where(t => !t.IsEmpty))
        {
            var status = track.Status switch
            {
                TrackStatus.Added => " (added)",
                TrackStatus.Removed => " (removed)",
                _ => string.Empty,
            };
            sb.Append("@@ ").Append(track.Label).Append(status).Append(" @@\n");
            foreach (var change in track.Changes)
            {
                sb.Append(FormatChange(change, diff.Left.TempoMap, diff.Right.TempoMap)).Append('\n');
            }

            if (track.OthersChanged)
            {
                sb.Append("  meta/sysex/other channel events differ\n");
            }
        }

        return sb.ToString();
    }

    public static string FormatJson(SongDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        var tracks = new JsonArray();
        foreach (var track in new[] { diff.TempoMap }.Concat(diff.Tracks).Where(t => !t.IsEmpty))
        {
            var changes = new JsonArray();
            foreach (var c in track.Changes)
            {
                var map = c.Kind == ChangeKind.Added ? diff.Right.TempoMap : diff.Left.TempoMap;
                changes.Add(new JsonObject
                {
                    ["change"] = c.Kind.ToString().ToLowerInvariant(),
                    ["tick"] = c.Tick,
                    ["position"] = map.FormatPosition(c.Tick),
                    ["before"] = ItemJson(c.Before),
                    ["after"] = ItemJson(c.After),
                });
            }

            tracks.Add(new JsonObject
            {
                ["track"] = track.Label,
                ["status"] = track.Status.ToString().ToLowerInvariant(),
                ["othersChanged"] = track.OthersChanged,
                ["changes"] = changes,
            });
        }

        var root = new JsonObject
        {
            ["identical"] = diff.IsEmpty,
            ["headerChanged"] = diff.HeaderChanged,
            ["tracks"] = tracks,
        };
        return root.ToJsonString(_jsonOptions);
    }

    public static string FormatConflicts(MergeResult result, TempoMap map)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(map);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{result.Conflicts.Count} conflict region(s); ours kept in the merged file\n");
        foreach (var c in result.Conflicts)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"\n<<< {c.Track} {map.FormatPosition(c.StartTick)} .. {map.FormatPosition(c.EndTick)}: {c.Description}\n");
            AppendSide(sb, "base  ", c.Base, map);
            AppendSide(sb, "ours  ", c.Ours, map);
            AppendSide(sb, "theirs", c.Theirs, map);
            sb.Append(">>>\n");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Canonical, line-per-item text form of a song. Stable across runs, suitable for git textconv.
    /// </summary>
    public static string Dump(SongModel song)
    {
        ArgumentNullException.ThrowIfNull(song);
        var map = song.TempoMap;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"format {song.Format}, division {song.Division}, {song.Tracks.Count} track(s)\n");
        sb.Append('[').Append(MidiDiff.TempoMapLabel).Append("]\n");
        foreach (var item in song.Conductor)
        {
            sb.Append(Line(item, map)).Append('\n');
        }

        for (var i = 0; i < song.Tracks.Count; i++)
        {
            var track = song.Tracks[i];
            sb.Append('[').Append(track.Label(i)).Append("]\n");
            foreach (var item in track.Items)
            {
                sb.Append(Line(item, map)).Append('\n');
            }

            foreach (var ev in track.Others.Where(e => !e.IsMeta(MidiEvent.MetaTrackName)))
            {
                sb.Append(CultureInfo.InvariantCulture, $"{map.FormatPosition(ev.Tick),-10} {OtherEvent(ev)}\n");
            }
        }

        return sb.ToString();
    }

    private static string Line(MidiItem item, TempoMap map) =>
        string.Create(CultureInfo.InvariantCulture, $"{map.FormatPosition(item.Tick),-10} {Describe(item, map)}");

    private static string OtherEvent(MidiEvent ev) => ev.Kind switch
    {
        MidiEventKind.Meta => string.Create(CultureInfo.InvariantCulture, $"meta 0x{ev.MetaType:X2} {Hex(ev.Data)}"),
        MidiEventKind.Sysex => string.Create(CultureInfo.InvariantCulture, $"sysex 0x{ev.Status:X2} {Hex(ev.Data)}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"event 0x{ev.Status:X2} {Hex(ev.Data)}"),
    };

    private static string Hex(byte[] data) => data.Length <= 32
        ? Convert.ToHexString(data)
        : Convert.ToHexString(data, 0, 32) + string.Create(CultureInfo.InvariantCulture, $"... ({data.Length} bytes)");

    private static string FormatChange(ItemChange change, TempoMap left, TempoMap right)
    {
        switch (change.Kind)
        {
            case ChangeKind.Added:
                return "+ " + Line(change.After!, right);
            case ChangeKind.Removed:
                return "- " + Line(change.Before!, left);
            default:
                var b = change.Before!;
                var a = change.After!;
                var parts = new List<string>();
                if (a.Tick != b.Tick)
                {
                    parts.Add($"moved {left.FormatPosition(b.Tick)} -> {right.FormatPosition(a.Tick)}");
                }

                if (a.Value != b.Value)
                {
                    var what = b.Kind == ItemKind.Note ? "vel" : "value";
                    parts.Add(string.Create(CultureInfo.InvariantCulture, $"{what} {b.Value} -> {a.Value}"));
                }

                if (a.Duration != b.Duration)
                {
                    parts.Add(string.Create(CultureInfo.InvariantCulture, $"len {b.Duration}t -> {a.Duration}t"));
                }

                return "~ " + Line(b, left) + " | " + string.Join(", ", parts);
        }
    }

    private static void AppendSide(StringBuilder sb, string label, IReadOnlyList<MidiItem> items, TempoMap map)
    {
        if (items.Count == 0)
        {
            sb.Append(label).Append(": (none)\n");
            return;
        }

        foreach (var item in items)
        {
            sb.Append(label).Append(": ").Append(Line(item, map)).Append('\n');
        }
    }

    private static JsonObject? ItemJson(MidiItem? item)
    {
        if (item is null)
        {
            return null;
        }

        return new JsonObject
        {
            ["kind"] = item.Kind.ToString(),
            ["tick"] = item.Tick,
            ["channel"] = item.Channel < 0 ? null : item.Channel + 1,
            ["key"] = item.Key,
            ["value"] = item.Value,
            ["duration"] = item.Duration,
        };
    }
}
