namespace MidiDiffMerge;

/// <summary>
/// A sounding note built from a note-on/note-off pair.
/// </summary>
public sealed record Note(long Tick, long Duration, int Pitch, int Velocity, int Channel);

/// <summary>
/// Pairs note-on and note-off events into <see cref="Note"/> records.
/// Overlapping notes of the same pitch and channel are closed first-in, first-out;
/// notes that are never released end at the supplied end tick.
/// </summary>
public static class NoteModel
{
    public static IReadOnlyList<Note> ExtractNotes(IEnumerable<MidiEvent> events, long? endTick = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        var open = new Dictionary<(int Channel, int Pitch), Queue<MidiEvent>>();
        var notes = new List<Note>();
        long lastTick = 0;
        foreach (var ev in events)
        {
            lastTick = Math.Max(lastTick, ev.Tick);
            if (ev.IsNoteOn)
            {
                var key = (ev.Channel, (int)ev.Data[0]);
                if (!open.TryGetValue(key, out var queue))
                {
                    queue = new Queue<MidiEvent>();
                    open[key] = queue;
                }

                queue.Enqueue(ev);
            }
            else if (ev.IsNoteOff)
            {
                var key = (ev.Channel, (int)ev.Data[0]);
                if (open.TryGetValue(key, out var queue) && queue.Count > 0)
                {
                    var on = queue.Dequeue();
                    notes.Add(new Note(on.Tick, ev.Tick - on.Tick, on.Data[0], on.Data[1], on.Channel));
                }
            }
        }

        var end = Math.Max(endTick ?? lastTick, lastTick);
        foreach (var queue in open.Values)
        {
            foreach (var on in queue)
            {
                notes.Add(new Note(on.Tick, end - on.Tick, on.Data[0], on.Data[1], on.Channel));
            }
        }

        return notes.OrderBy(n => n.Tick).ThenBy(n => n.Channel).ThenBy(n => n.Pitch).ToList();
    }

    public static IEnumerable<MidiEvent> ToEvents(Note note)
    {
        ArgumentNullException.ThrowIfNull(note);
        yield return MidiEvent.NoteOn(note.Tick, note.Channel, note.Pitch, note.Velocity);
        yield return MidiEvent.NoteOff(note.Tick + note.Duration, note.Channel, note.Pitch);
    }

    public static string PitchName(int pitch)
    {
        string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        return names[pitch % 12] + ((pitch / 12) - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
