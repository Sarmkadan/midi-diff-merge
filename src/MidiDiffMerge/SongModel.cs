namespace MidiDiffMerge;

/// <summary>
/// Semantic content of one track: diffable items plus every other event kept verbatim.
/// </summary>
public sealed class TrackModel
{
    public TrackModel(string? name, IEnumerable<MidiItem> items, IEnumerable<MidiEvent>? others = null, long endTick = 0)
    {
        Name = name;
        var list = items.ToList();
        list.Sort(MidiItem.Order);
        Items = list;
        Others = others?.ToList() ?? [];
        EndTick = endTick;
    }

    public string? Name { get; }

    public IReadOnlyList<MidiItem> Items { get; }

    /// <summary>
    /// Events not modelled as items (track name and other meta events, sysex, pitch bend, aftertouch).
    /// </summary>
    public IReadOnlyList<MidiEvent> Others { get; }

    public long EndTick { get; }

    /// <summary>
    /// Most frequent channel among items and channel events, or -1 for tracks without channel data.
    /// </summary>
    public int PrimaryChannel =>
        Items.Where(i => i.Channel >= 0).Select(i => i.Channel)
            .Concat(Others.Where(e => e.Kind == MidiEventKind.Channel).Select(e => e.Channel))
            .GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.Key).DefaultIfEmpty(-1).First();

    public string Label(int index)
    {
        if (!string.IsNullOrEmpty(Name))
        {
            return MakeVisible(Name);
        }

        var channel = PrimaryChannel;
        return channel >= 0
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"channel {channel + 1}")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"track {index}");
    }

    public static TrackModel Empty { get; } = new(null, []);

    /// <summary>
    /// Replaces control and line-breaking or bidirectional characters with <c>\uXXXX</c> so a name from an
    /// untrusted file cannot emit terminal sequences or break the one-line-per-item output. Returns the input
    /// itself when nothing needs escaping.
    /// </summary>
    private static string MakeVisible(string text)
    {
        var first = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (NeedsEscape(text[i]))
            {
                first = i;
                break;
            }
        }

        if (first < 0)
        {
            return text;
        }

        var sb = new System.Text.StringBuilder(text.Length + 16);
        sb.Append(text, 0, first);
        for (var i = first; i < text.Length; i++)
        {
            var c = text[i];
            if (NeedsEscape(c))
            {
                sb.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static bool NeedsEscape(char c) =>
        char.IsControl(c)
        || c is '\u2028' or '\u2029' or '\u200E' or '\u200F'
        || c is >= '\u202A' and <= '\u202E'
        || c is >= '\u2066' and <= '\u2069';
}

/// <summary>
/// Semantic view of a whole SMF: tempo map items (from any track) and per-track content.
/// Format 0 files are split into one track per channel plus a global track, and flattened again on write.
/// </summary>
public sealed class SongModel
{
    public SongModel(int format, int division, IEnumerable<MidiItem> conductor, IEnumerable<TrackModel> tracks)
    {
        Format = format;
        Division = division;
        var list = conductor.ToList();
        list.Sort(MidiItem.Order);
        Conductor = list;
        Tracks = tracks.ToList();
        Smpte = SmpteTiming.FromDivision(division);
        TempoMap = Smpte is null
            ? TempoMap.FromItems(division, Conductor)
            : new TempoMap(Smpte);
    }

    public int Format { get; }

    public int Division { get; }

    /// <summary>
    /// Ticks per quarter note, or 0 for SMPTE divisions (see <see cref="Smpte"/>).
    /// </summary>
    public int TicksPerQuarter => Smpte is null ? Division : 0;

    /// <summary>
    /// Frame timing when the division is SMPTE-based; null for ticks-per-quarter-note files.
    /// </summary>
    public SmpteTiming? Smpte { get; }

    /// <summary>
    /// Tempo and time signature items.
    /// </summary>
    public IReadOnlyList<MidiItem> Conductor { get; }

    public IReadOnlyList<TrackModel> Tracks { get; }

    public TempoMap TempoMap { get; }

    public static SongModel Load(string path) => FromFile(SmfReader.ReadFile(path));

    public static SongModel FromFile(MidiFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var conductor = new List<MidiItem>();
        var tracks = new List<TrackModel>();
        foreach (var track in file.Tracks)
        {
            var end = track.Events.Count == 0 ? 0 : track.Events.Max(e => e.Tick);
            if (file.Format == 0)
            {
                var global = new List<MidiEvent>();
                var byChannel = new SortedDictionary<int, List<MidiEvent>>();
                foreach (var ev in track.Events)
                {
                    if (ev.Kind == MidiEventKind.Channel)
                    {
                        if (!byChannel.TryGetValue(ev.Channel, out var list))
                        {
                            list = [];
                            byChannel[ev.Channel] = list;
                        }

                        list.Add(ev);
                    }
                    else
                    {
                        global.Add(ev);
                    }
                }

                tracks.Add(BuildTrack(global, conductor, end));
                foreach (var list in byChannel.Values)
                {
                    tracks.Add(BuildTrack(list, conductor, end));
                }
            }
            else
            {
                tracks.Add(BuildTrack(track.Events, conductor, end));
            }
        }

        return new SongModel(file.Format, file.Division, conductor, tracks);
    }

    public MidiFile ToFile(int? format = null)
    {
        var targetFormat = format ?? Format;
        var perTrack = Tracks.Select(t => TrackEvents(t)).ToList();
        if (perTrack.Count == 0)
        {
            perTrack.Add([]);
        }

        perTrack[0].AddRange(Conductor.SelectMany(i => i.ToEvents()).Select(e => (Event: e, ZeroLengthOff: false)));
        var ends = Tracks.Select(t => t.EndTick).DefaultIfEmpty(0).ToList();

        if (targetFormat == 0)
        {
            var all = perTrack.SelectMany(x => x).ToList();
            return new MidiFile(0, Division, [Finish(all, ends.Max())]);
        }

        var tracks = perTrack.Select((events, i) => Finish(events, i < ends.Count ? ends[i] : 0));
        return new MidiFile(targetFormat, Division, tracks);
    }

    /// <summary>
    /// Copy of this song on another ticks-per-quarter grid. Ticks are scaled by the ratio of the two resolutions,
    /// rounded half up; note durations are the difference of scaled end and start ticks, so notes that touched
    /// before the rescale still touch after it. Returns this instance when the resolution is unchanged.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticksPerQuarter"/> is outside 1 to 32767.</exception>
    /// <exception cref="InvalidOperationException">This song has an SMPTE division, which has no quarter-note grid.</exception>
    public SongModel Rescale(int ticksPerQuarter)
    {
        if (ticksPerQuarter < 1 || ticksPerQuarter > 0x7FFF)
        {
            throw new ArgumentOutOfRangeException(nameof(ticksPerQuarter), ticksPerQuarter, "Ticks per quarter must be between 1 and 32767.");
        }

        if (Smpte is not null)
        {
            throw new InvalidOperationException($"Cannot rescale SMPTE division 0x{Division:X4}; it has no ticks-per-quarter grid.");
        }

        if (ticksPerQuarter == Division)
        {
            return this;
        }

        long from = Division;
        long to = ticksPerQuarter;
        long Scale(long t) => (t * to + from / 2) / from;

        MidiItem ScaleItem(MidiItem item) =>
            item with { Tick = Scale(item.Tick), Duration = Scale(item.EndTick) - Scale(item.Tick) };

        var tracks = Tracks.Select(t => new TrackModel(
            t.Name,
            t.Items.Select(ScaleItem),
            t.Others.Select(e => e with { Tick = Scale(e.Tick) }),
            Scale(t.EndTick)));
        return new SongModel(Format, ticksPerQuarter, Conductor.Select(ScaleItem), tracks);
    }

    private static TrackModel BuildTrack(IEnumerable<MidiEvent> events, List<MidiItem> conductor, long end)
    {
        var list = events.ToList();
        var items = new List<MidiItem>();
        var others = new List<MidiEvent>();
        string? name = null;
        foreach (var ev in list)
        {
            if (ev.IsMeta(MidiEvent.MetaTempo) && ev.Data.Length >= 3)
            {
                conductor.Add(MidiItem.Tempo(ev.Tick, (ev.Data[0] << 16) | (ev.Data[1] << 8) | ev.Data[2]));
            }
            else if (ev.IsMeta(MidiEvent.MetaTimeSignature) && ev.Data.Length >= 4)
            {
                conductor.Add(MidiItem.TimeSignature(ev.Tick, ev.Data[0], ev.Data[1], ev.Data[2], ev.Data[3]));
            }
            else if (ev.IsMeta(MidiEvent.MetaEndOfTrack) || ev.IsNoteOn || ev.IsNoteOff)
            {
                continue;
            }
            else if (ev.Kind == MidiEventKind.Channel && ev.Command == 0xB0)
            {
                items.Add(new MidiItem(ItemKind.ControlChange, ev.Tick, ev.Channel, ev.Data[0], ev.Data[1]));
            }
            else if (ev.Kind == MidiEventKind.Channel && ev.Command == 0xC0)
            {
                items.Add(new MidiItem(ItemKind.ProgramChange, ev.Tick, ev.Channel, ev.Data[0], 0));
            }
            else
            {
                if (name is null && ev.IsMeta(MidiEvent.MetaTrackName))
                {
                    name = MidiText.Decode(ev.Data);
                }

                others.Add(ev);
            }
        }

        items.AddRange(NoteModel.ExtractNotes(list, end).Select(MidiItem.FromNote));
        return new TrackModel(name, items, others, end);
    }

    /// <summary>
    /// Events of a track, each flagged when it is the note-off of a zero-length note.
    /// </summary>
    private static List<(MidiEvent Event, bool ZeroLengthOff)> TrackEvents(TrackModel track)
    {
        var events = track.Others.Select(e => (Event: e, ZeroLengthOff: false)).ToList();
        foreach (var item in track.Items)
        {
            var zeroLength = item.Kind == ItemKind.Note && item.Duration == 0;
            events.AddRange(item.ToEvents().Select(e => (Event: e, ZeroLengthOff: zeroLength && e.IsNoteOff)));
        }

        return events;
    }

    private static MidiTrack Finish(List<(MidiEvent Event, bool ZeroLengthOff)> events, long endTick)
    {
        var ordered = events
            .Select((e, i) => (Event: e.Event, ZeroLengthOff: e.ZeroLengthOff, Index: i))
            .OrderBy(x => x.Event.Tick)
            .ThenBy(x => Rank(x.Event, x.ZeroLengthOff))
            .ThenBy(x => x.Index)
            .Select(x => x.Event)
            .ToList();
        var last = ordered.Count == 0 ? 0 : ordered[^1].Tick;
        ordered.Add(MidiEvent.EndOfTrack(Math.Max(last, endTick)));
        return new MidiTrack(ordered);
    }

    private static int Rank(MidiEvent ev, bool zeroLengthOff)
    {
        if (ev.IsNoteOff)
        {
            // A zero-length note's off must follow its own on, so it ranks after note-ons at the same tick.
            return zeroLengthOff ? 7 : 0;
        }

        return ev.Kind switch
        {
            MidiEventKind.Meta => 1,
            MidiEventKind.Sysex => 2,
            _ => ev.Command switch
            {
                0xC0 => 3,
                0xB0 => 4,
                0x90 => 6,
                _ => 5,
            },
        };
    }
}
