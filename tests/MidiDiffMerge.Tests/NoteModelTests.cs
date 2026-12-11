namespace MidiDiffMerge.Tests;

public class NoteModelTests
{
    [Fact]
    public void ExtractNotes_PairsNoteOnWithNoteOffAndZeroVelocity()
    {
        MidiEvent[] events =
        [
            MidiEvent.NoteOn(0, 0, 60, 100),
            MidiEvent.NoteOn(10, 1, 64, 80),
            MidiEvent.NoteOff(480, 0, 60),
            MidiEvent.NoteOn(500, 1, 64, 0),
        ];

        var notes = NoteModel.ExtractNotes(events);

        Assert.Equal(new Note(0, 480, 60, 100, 0), notes[0]);
        Assert.Equal(new Note(10, 490, 64, 80, 1, 64, ZeroVelocityOff: true), notes[1]);
    }

    [Fact]
    public void ExtractNotes_KeepsReleaseVelocity_AndZeroVelocityOffForm()
    {
        MidiEvent[] events =
        [
            MidiEvent.NoteOn(0, 0, 60, 100),
            MidiEvent.NoteOff(480, 0, 60, 20),
            MidiEvent.NoteOn(0, 0, 62, 90),
            MidiEvent.NoteOn(480, 0, 62, 0),
        ];

        var notes = NoteModel.ExtractNotes(events);

        Assert.Equal(new Note(0, 480, 60, 100, 0, 20, false), notes[0]);
        Assert.Equal(new Note(0, 480, 62, 90, 0, 64, true), notes[1]);
        Assert.True(MidiEvent.NoteOn(480, 0, 62, 0).ContentEquals(NoteModel.ToEvents(notes[1]).Last()));
        Assert.True(MidiEvent.NoteOff(480, 0, 60, 20).ContentEquals(NoteModel.ToEvents(notes[0]).Last()));
    }

    [Fact]
    public void ExtractNotes_OverlappingSamePitch_ClosesFirstInFirstOut()
    {
        MidiEvent[] events =
        [
            MidiEvent.NoteOn(0, 0, 60, 100),
            MidiEvent.NoteOn(100, 0, 60, 50),
            MidiEvent.NoteOff(200, 0, 60),
            MidiEvent.NoteOff(300, 0, 60),
        ];

        var notes = NoteModel.ExtractNotes(events);

        Assert.Equal(200, notes[0].Duration);
        Assert.Equal(100, notes[0].Velocity);
        Assert.Equal(200, notes[1].Duration);
        Assert.Equal(50, notes[1].Velocity);
    }

    [Fact]
    public void ExtractNotes_UnterminatedNote_EndsAtTrackEnd_AndStrayOffIsIgnored()
    {
        MidiEvent[] events = [MidiEvent.NoteOff(0, 0, 50), MidiEvent.NoteOn(100, 0, 60, 90)];

        var notes = NoteModel.ExtractNotes(events, endTick: 1000);

        Assert.Equal(new Note(100, 900, 60, 90, 0), Assert.Single(notes));
    }

    [Theory]
    [InlineData(60, "C4")]
    [InlineData(61, "C#4")]
    [InlineData(0, "C-1")]
    [InlineData(127, "G9")]
    [InlineData(-1, "B-2")]
    [InlineData(-12, "C-2")]
    [InlineData(-13, "B-3")]
    [InlineData(128, "G#9")]
    public void PitchName_UsesMiddleCAsC4(int pitch, string expected)
    {
        Assert.Equal(expected, NoteModel.PitchName(pitch));
    }

    [Fact]
    public void FormatText_NoteWithNegativePitch_DoesNotThrow()
    {
        var left = SongBuilder.Song(SongBuilder.Track("Piano", SongBuilder.N(0, -1)));
        var right = SongBuilder.Song(SongBuilder.Track("Piano"));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(left, right));

        Assert.Contains("B-2", text, StringComparison.Ordinal);
    }
}
