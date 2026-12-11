using System.Text.Json;
using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class TrackEndDiffTests
{
    private static SongModel SongWithEnd(long endTick) =>
        Song(new TrackModel("Piano", [N(0, 60), N(480, 62)], [MidiEvent.TrackName(0, "Piano")], endTick));

    [Fact]
    public void Compare_OnlyEndTickDiffers_IsNotEmpty()
    {
        var diff = MidiDiff.Compare(SongWithEnd(1920), SongWithEnd(3840));

        Assert.False(diff.IsEmpty);
        Assert.True(Assert.Single(diff.Tracks, t => !t.IsEmpty).EndChanged);
    }

    [Fact]
    public void Compare_SameEnd_StaysEmpty()
    {
        var diff = MidiDiff.Compare(SongWithEnd(1920), SongWithEnd(1920));

        Assert.True(diff.IsEmpty);
        Assert.All(diff.Tracks, t => Assert.False(t.EndChanged));
    }

    [Fact]
    public void FormatText_EndChange_ContainsTrackEndLine()
    {
        var text = ReportFormatter.FormatText(MidiDiff.Compare(SongWithEnd(1920), SongWithEnd(3840)));

        Assert.Contains("\n  track end 2:1 -> 3:1\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("no semantic differences", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatJson_EndChange_HasEndChangedTrue()
    {
        using var doc = JsonDocument.Parse(ReportFormatter.FormatJson(MidiDiff.Compare(SongWithEnd(1920), SongWithEnd(3840))));

        var track = doc.RootElement.GetProperty("tracks")[0];
        Assert.True(track.GetProperty("endChanged").GetBoolean());
        Assert.Equal(0, track.GetProperty("changes").GetArrayLength());
    }
}
