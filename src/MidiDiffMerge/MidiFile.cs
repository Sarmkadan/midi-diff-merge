namespace MidiDiffMerge;

/// <summary>
/// Raw, event-level representation of a Standard MIDI File.
/// </summary>
public sealed class MidiFile
{
    public MidiFile(int format, int division, IEnumerable<MidiTrack>? tracks = null)
    {
        if (format is < 0 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(format), "SMF format must be 0, 1 or 2.");
        }

        Format = format;
        Division = division;
        Tracks = tracks?.ToList() ?? [];
    }

    public int Format { get; }

    /// <summary>
    /// Raw division word from the header. Positive values are ticks per quarter note.
    /// </summary>
    public int Division { get; }

    public IList<MidiTrack> Tracks { get; }

    /// <summary>
    /// Ticks per quarter note, or 0 for SMPTE divisions (see <see cref="SmpteTiming"/>), which have no quarter-note length.
    /// </summary>
    public int TicksPerQuarter => (Division & 0x8000) != 0 ? 0 : Division;
}

/// <summary>
/// One MTrk chunk: events in file order with absolute ticks, including the end-of-track meta event.
/// </summary>
public sealed class MidiTrack
{
    public MidiTrack(IEnumerable<MidiEvent>? events = null)
    {
        Events = events?.ToList() ?? [];
    }

    public IList<MidiEvent> Events { get; }

    public string? Name
    {
        get
        {
            var ev = Events.FirstOrDefault(e => e.IsMeta(MidiEvent.MetaTrackName));
            return ev is null ? null : System.Text.Encoding.Latin1.GetString(ev.Data);
        }
    }
}

/// <summary>
/// Thrown when a byte stream is not a valid Standard MIDI File.
/// </summary>
public sealed class MidiFormatException : Exception
{
    public MidiFormatException()
    {
    }

    public MidiFormatException(string message)
        : base(message)
    {
    }

    public MidiFormatException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
