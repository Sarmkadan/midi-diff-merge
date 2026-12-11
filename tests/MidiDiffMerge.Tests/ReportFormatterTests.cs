using System.Globalization;
using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class ReportFormatterTests
{
    private static void WithCulture(string name, Action body)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            body();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static string[] Lines(string text) => text.TrimEnd('\n').Split('\n');

    [Fact]
    public void Describe_Tempo_UsesDecimalPointUnderGermanCulture()
    {
        WithCulture("de-DE", () =>
        {
            var text = ReportFormatter.Describe(MidiItem.Tempo(0, 512_000), new TempoMap(480));

            Assert.Contains("tempo 117.19 bpm (512000 us/qn)", text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void FormatLength_FractionalBeats_UsesDecimalPoint()
    {
        WithCulture("de-DE", () =>
        {
            var map = new TempoMap(480);

            Assert.Equal("0.333 beats", map.FormatLength(0, 160));
            Assert.Equal("1 beat", map.FormatLength(0, 480));
        });
    }

    [Fact]
    public void FormatJson_EnumNamesAreLowercaseAsciiUnderTurkishCulture()
    {
        var a = Song(Track("Piano", N(0, 60)));
        var b = Song(Track("Piano", N(0, 60), N(480, 62)));
        var diff = MidiDiff.Compare(a, b);

        WithCulture("tr-TR", () =>
        {
            var json = ReportFormatter.FormatJson(diff);

            Assert.Contains("\"change\": \"added\"", json, StringComparison.Ordinal);
            Assert.Contains("\"status\": \"modified\"", json, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void FormatText_IdenticalSongs_PrintsNoSemanticDifferences()
    {
        var a = Song(Track("Piano", N(0, 60), N(480, 62)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, RoundTrip(a)), "a", "b");

        Assert.Equal("--- a\n+++ b\nno semantic differences\n", text);
    }

    [Fact]
    public void FormatText_AddedAndRemovedTracks_AreLabelled()
    {
        var a = Song(Track("Drums", N(0, 36)), Track("Piano", N(0, 60)));
        var b = Song(Track("Bass", N(0, 40)), Track("Piano", N(0, 60)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, b), "a", "b");

        Assert.Contains("@@ Bass (added) @@", text, StringComparison.Ordinal);
        Assert.Contains("@@ Drums (removed) @@", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatText_ChangedNote_ListsVelocityAndLength()
    {
        var a = Song(Track("Piano", N(0, 60, 480, 80)));
        var b = Song(Track("Piano", N(0, 60, 960, 104)));

        var text = ReportFormatter.FormatText(MidiDiff.Compare(a, b), "a", "b");

        var line = Lines(text).Single(l => l.StartsWith("~ 1:1", StringComparison.Ordinal));
        Assert.Contains("vel 80 -> 104", line, StringComparison.Ordinal);
        Assert.Contains("len 480t -> 960t", line, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatConflicts_ListsBaseOursTheirs()
    {
        var baseSong = Song(Track("Piano", N(0, 60)));
        var ours = Song(Track("Piano", N(0, 60, 480, 1)));
        var theirs = Song(Track("Piano", N(0, 60, 480, 2)));
        var result = new ThreeWayMerger().Merge(baseSong, ours, theirs);

        var text = ReportFormatter.FormatConflicts(result, baseSong.TempoMap);
        var lines = Lines(text);

        Assert.Equal("1 conflict region(s); ours kept in the merged file", lines[0]);
        Assert.Contains(lines, l => l.StartsWith("<<< Piano 1:1 .. 1:2: note C4 changed differently", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("base  : ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("ours  : ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("theirs: ", StringComparison.Ordinal));
        Assert.Equal(">>>", lines[^1]);
    }

    [Fact]
    public void FormatConflicts_MissingSide_PrintsNone()
    {
        var baseSong = Song(Track("Piano", N(0, 60)));
        var ours = Song(Track("Piano"));
        var theirs = Song(Track("Piano", N(0, 60, 480, 2)));
        var result = new ThreeWayMerger().Merge(baseSong, ours, theirs);

        var text = ReportFormatter.FormatConflicts(result, baseSong.TempoMap);

        Assert.Contains("ours  : (none)", Lines(text), StringComparer.Ordinal);
    }

    [Fact]
    public void Dump_LongSysex_IsTruncatedTo32Bytes()
    {
        var track = new TrackModel("T", [], [MidiEvent.Sysex(0, new byte[40])], 0);

        var text = ReportFormatter.Dump(Song(track));

        var expected = "sysex 0xF0 " + new string('0', 64) + "... (40 bytes, sha256 ";
        Assert.Contains(Lines(text), l => l.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Dump_IsStableAcrossCultures()
    {
        var song = Song(
            [MidiItem.Tempo(0, 512_000), MidiItem.TimeSignature(0, 4, 2)],
            Track("Piano", N(0, 60, 160), Cc(480, 7, 100)));

        string? german = null;
        string? english = null;
        WithCulture("en-US", () => english = ReportFormatter.Dump(song));
        WithCulture("de-DE", () => german = ReportFormatter.Dump(song));

        Assert.NotNull(english);
        Assert.Equal(english, german);
    }
}
