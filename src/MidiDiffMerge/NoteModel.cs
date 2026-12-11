namespace MidiDiffMerge;

/// <summary>
/// A sounding note built from a note-on/note-off pair.
/// <see cref="OffVelocity"/> is the release velocity (0-127) of a 0x80 note-off, or 64 when none was recorded.
/// <see cref="ZeroVelocityOff"/> is true when the note was released by a 0x90 note-on with velocity 0,
/// which is then written back in that form.
/// </summary>
public sealed record Note(long Tick, long Duration, int Pitch, int Velocity, int Channel, int OffVelocity = 64, bool ZeroVelocityOff = false);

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
                    var zeroVelocity = ev.Command == 0x90;
                    var offVelocity = zeroVelocity ? 64 : ev.Data[1];
                    notes.Add(new Note(on.Tick, ev.Tick - on.Tick, on.Data[0], on.Data[1], on.Channel, offVelocity, zeroVelocity));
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
        var off = note.Tick + note.Duration;
        yield return note.ZeroVelocityOff
            ? MidiEvent.NoteOn(off, note.Channel, note.Pitch, 0)
            : MidiEvent.NoteOff(off, note.Channel, note.Pitch, note.OffVelocity);
    }

    public static string PitchName(int pitch)
    {
        string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        // Floor division and modulo so that negative pitches map to the octave below C0 instead of an invalid index.
        var octave = pitch / 12;
        var index = pitch % 12;
        if (index < 0)
        {
            index += 12;
            octave--;
        }

        return names[index] + (octave - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
