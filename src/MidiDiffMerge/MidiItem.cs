namespace MidiDiffMerge;

/// <summary>
/// Kind of a semantic item that takes part in diff and merge.
/// </summary>
public enum ItemKind
{
    TimeSignature,
    Tempo,
    ProgramChange,
    ControlChange,
    Note,
}

/// <summary>
/// Uniform semantic unit used by the diff and merge engines.
/// <list type="bullet">
/// <item>Note: Key = pitch, Value = velocity, Duration = length in ticks.</item>
/// <item>ControlChange: Key = controller, Value = controller value.</item>
/// <item>ProgramChange: Key = program, Value = 0.</item>
/// <item>Tempo: Value = microseconds per quarter note, Channel = -1.</item>
/// <item>TimeSignature: Value packs numerator, denominator power, clocks and 32nds (one byte each, high to low).</item>
/// </list>
/// </summary>
public sealed record MidiItem(ItemKind Kind, long Tick, int Channel, int Key, int Value, long Duration = 0)
{
    public long EndTick => Tick + Duration;

    /// <summary>
    /// Note only: release velocity written with the note-off. Not part of identity; compared only when
    /// <see cref="DiffOptions.CompareOffVelocity"/> is set.
    /// </summary>
    public int OffVelocity { get; init; } = 64;

    /// <summary>
    /// Note only: true when the note-off was a 0x90 note-on with velocity 0 and is written back in that form.
    /// </summary>
    public bool ZeroVelocityOff { get; init; }

    public static MidiItem FromNote(Note note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return new MidiItem(ItemKind.Note, note.Tick, note.Channel, note.Pitch, note.Velocity, note.Duration)
        {
            OffVelocity = note.OffVelocity,
            ZeroVelocityOff = note.ZeroVelocityOff,
        };
    }

    public static MidiItem TimeSignature(long tick, int numerator, int denominatorPower, int clocks = 24, int thirtySeconds = 8) =>
        new(ItemKind.TimeSignature, tick, -1, 0, (numerator << 24) | (denominatorPower << 16) | (clocks << 8) | thirtySeconds);

    public static MidiItem Tempo(long tick, int microsecondsPerQuarter) => new(ItemKind.Tempo, tick, -1, 0, microsecondsPerQuarter);

    public int Numerator => (Value >> 24) & 0xFF;

    // Powers above 30 are clamped to 30: C# masks shift counts to 5 bits, so larger powers would wrap to 1 or a negative value.
    public int Denominator => 1 << Math.Min((Value >> 16) & 0xFF, 30);

    public IEnumerable<MidiEvent> ToEvents()
    {
        switch (Kind)
        {
            case ItemKind.Note:
                return NoteModel.ToEvents(new Note(Tick, Duration, Key, Value, Channel, OffVelocity, ZeroVelocityOff));
            case ItemKind.ControlChange:
                return [MidiEvent.ControlChange(Tick, Channel, Key, Value)];
            case ItemKind.ProgramChange:
                return [MidiEvent.ProgramChange(Tick, Channel, Key)];
            case ItemKind.Tempo:
                return [MidiEvent.Tempo(Tick, Value)];
            case ItemKind.TimeSignature:
                return [MidiEvent.TimeSignature(Tick, (Value >> 24) & 0xFF, (Value >> 16) & 0xFF, (Value >> 8) & 0xFF, Value & 0xFF)];
            default:
                throw new InvalidOperationException($"Unknown item kind {Kind}.");
        }
    }

    internal static int Order(MidiItem a, MidiItem b)
    {
        var c = a.Tick.CompareTo(b.Tick);
        if (c == 0)
        {
            c = a.Kind.CompareTo(b.Kind);
        }

        if (c == 0)
        {
            c = a.Channel.CompareTo(b.Channel);
        }

        if (c == 0)
        {
            c = a.Key.CompareTo(b.Key);
        }

        if (c == 0)
        {
            c = a.Duration.CompareTo(b.Duration);
        }

        if (c == 0)
        {
            c = a.Value.CompareTo(b.Value);
        }

        return c;
    }
}
