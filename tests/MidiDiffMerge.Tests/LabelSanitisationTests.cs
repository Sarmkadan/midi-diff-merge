using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class LabelSanitisationTests
{
    [Fact]
    public void Label_PlainName_IsReturnedUnchanged()
    {
        var name = "Piano";
        var track = new TrackModel(name, []);

        Assert.Same(name, track.Label(0));
    }

    [Fact]
    public void Label_EscapeSequence_IsMadeVisible()
    {
        var track = new TrackModel("\u001B[2JPiano", []);

        Assert.Equal("\\u001B[2JPiano", track.Label(0));
    }

    [Fact]
    public void Label_NewLine_IsEscaped()
    {
        var label = new TrackModel("A\n@@ Fake @@", []).Label(0);

        Assert.DoesNotContain('\n', label);
        Assert.Contains("\\u000A", label);
    }

    [Fact]
    public void Label_C1AndBidiControls_AreEscaped()
    {
        var track = new TrackModel("A\u0085B\u202EC\u2066D", []);

        Assert.Equal("A\\u0085B\\u202EC\\u2066D", track.Label(0));
    }

    [Fact]
    public void Label_NonAsciiLetters_AreKept()
    {
        Assert.Equal("Flöte", new TrackModel("Flöte", []).Label(0));
        Assert.Equal("Пианино", new TrackModel("Пианино", []).Label(0));
    }

    [Fact]
    public void Label_NameOnlyOfEscapedCharacters_StillCountsAsName()
    {
        var track = new TrackModel("\u001B", [], null, 0);

        Assert.Equal("\\u001B", track.Label(3));
    }

    [Fact]
    public void Name_StaysRaw()
    {
        var track = new TrackModel("\u001B[2JPiano", []);

        Assert.Equal("\u001B[2JPiano", track.Name);
    }

    [Fact]
    public void FormatText_MaliciousTrackName_ProducesNoControlCharactersExceptLineFeed()
    {
        const string Malicious = "X\u001B]0;pwned\u0007\r\nY";
        var plain = Diff("XY");

        var output = ReportFormatter.FormatText(Diff(Malicious));

        Assert.All(output, c => Assert.True(c == '\n' || !char.IsControl(c), $"control character U+{(int)c:X4} in output"));
        Assert.Equal(ReportFormatter.FormatText(plain).Split('\n').Length, output.Split('\n').Length);
    }

    [Fact]
    public void Dump_MaliciousTrackName_KeepsOneHeaderLinePerTrack()
    {
        var song = Song(Track("X\n[Forged]\r\nY", N(0, 60)), Track("Bass", N(0, 36)));

        var lines = ReportFormatter.Dump(song).Split('\n');

        Assert.Equal(song.Tracks.Count + 1, lines.Count(l => l.StartsWith('[')));
    }

    private static SongDiff Diff(string trackName)
    {
        var left = Song(Track(trackName, N(0, 60)));
        var right = Song(Track(trackName, N(0, 62)));
        return MidiDiff.Compare(left, right);
    }
}
