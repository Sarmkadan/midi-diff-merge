using System.Text;

namespace MidiDiffMerge.Tests;

public class MidiTextTests
{
    [Fact]
    public void Decode_Utf8_ReturnsUnicode()
    {
        var bytes = Encoding.UTF8.GetBytes("Пианино");

        Assert.Equal("Пианино", MidiText.Decode(bytes));
    }

    [Fact]
    public void Decode_Latin1Fallback_WhenNotValidUtf8()
    {
        byte[] bytes = [0x46, 0x6C, 0xF6, 0x74, 0x65];

        Assert.Equal("Flöte", MidiText.Decode(bytes));
    }

    [Fact]
    public void Decode_Ascii_Unchanged()
    {
        Assert.Equal("Piano", MidiText.Decode(Encoding.ASCII.GetBytes("Piano")));
    }

    [Fact]
    public void Decode_Empty_ReturnsEmptyString()
    {
        Assert.Equal(string.Empty, MidiText.Decode([]));
    }

    [Fact]
    public void Decode_StripsUtf8Bom()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Piano")];

        Assert.Equal("Piano", MidiText.Decode(bytes));
    }

    [Theory]
    [InlineData("Piano")]
    [InlineData("Flöte")]
    [InlineData("Пианино")]
    [InlineData("ピアノ")]
    [InlineData("Ã©")]
    public void Encode_ThenDecode_RoundTripsArbitraryStrings(string text)
    {
        Assert.Equal(text, MidiText.Decode(MidiText.Encode(text)));
    }

    [Fact]
    public void TrackName_NonLatinName_SurvivesSmfRoundTrip()
    {
        var file = new MidiFile(1, 480, [new MidiTrack([MidiEvent.TrackName(0, "Пианино"), MidiEvent.EndOfTrack(0)])]);

        var bytes = SmfWriter.ToBytes(file);

        Assert.Equal("Пианино", SmfReader.Read(bytes).Tracks[0].Name);
        Assert.Equal("Пианино", SongModel.FromFile(SmfReader.Read(bytes)).Tracks[0].Name);
    }

    [Fact]
    public void Diff_Utf8NamedTracks_AlignByName()
    {
        var left = SongBuilder.Song(SongBuilder.Track("Flöte", SongBuilder.N(0, 60)));
        var right = SongBuilder.Song(SongBuilder.Track("Flöte", SongBuilder.N(0, 62)));
        var leftUtf8 = SongBuilder.RoundTrip(left);
        var rightUtf8 = SongBuilder.RoundTrip(right);

        var diff = MidiDiff.Compare(leftUtf8, rightUtf8);

        var track = Assert.Single(diff.Tracks);
        Assert.Equal("Flöte", track.Label);
        Assert.Equal(0, track.LeftIndex);
        Assert.Equal(0, track.RightIndex);
    }

    [Fact]
    public void FromFile_Latin1NamedFile_KeepsOriginalNameBytesOnWrite()
    {
        byte[] nameBytes = [0x46, 0x6C, 0xF6, 0x74, 0x65];
        var file = new MidiFile(1, 480, [new MidiTrack([MidiEvent.Meta(0, MidiEvent.MetaTrackName, nameBytes), MidiEvent.EndOfTrack(0)])]);

        var written = SongModel.FromFile(file).ToFile();

        var nameEvent = written.Tracks[0].Events.Single(e => e.IsMeta(MidiEvent.MetaTrackName));
        Assert.Equal(nameBytes, nameEvent.Data);
    }
}
