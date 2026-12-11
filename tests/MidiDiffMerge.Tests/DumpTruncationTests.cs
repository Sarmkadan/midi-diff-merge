using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public class DumpTruncationTests
{
    private static SongModel SongWithSysex(byte[] data) =>
        Song(new TrackModel("T", [], [MidiEvent.Sysex(0, data)], 0));

    [Fact]
    public void Dump_SysexLongerThan32BytesDifferingAtByte40_DiffersInText()
    {
        var a = new byte[64];
        var b = new byte[64];
        Array.Fill(a, (byte)0x11);
        Array.Fill(b, (byte)0x11);
        b[40] = 0x22;

        var textA = ReportFormatter.Dump(SongWithSysex(a));
        var textB = ReportFormatter.Dump(SongWithSysex(b));

        Assert.NotEqual(textA, textB);
    }

    [Fact]
    public void Dump_SysexOf32Bytes_IsFullHexWithoutDigest()
    {
        var data = new byte[32];
        Array.Fill(data, (byte)0xAB);

        var text = ReportFormatter.Dump(SongWithSysex(data));

        Assert.Contains(Convert.ToHexString(data), text);
        Assert.DoesNotContain("sha256", text);
    }

    [Fact]
    public void Dump_IsStableForSamePayload()
    {
        var data = new byte[64];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)i;
        }

        var first = ReportFormatter.Dump(SongWithSysex(data));
        var second = ReportFormatter.Dump(SongWithSysex((byte[])data.Clone()));

        Assert.Equal(first, second);
    }
}
