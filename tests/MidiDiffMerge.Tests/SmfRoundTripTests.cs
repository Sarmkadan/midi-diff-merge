namespace MidiDiffMerge.Tests;

public class SmfRoundTripTests
{
    // Format 0, division 96: tempo, note on with running status, note off via velocity 0, sysex, end of track.
    private static readonly byte[] _handMade =
    [
        0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96,
        0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 30,
        0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20,
        0x00, 0x90, 0x3C, 0x64,
        0x00, 0x40, 0x50,
        0x60, 0x3C, 0x00,
        0x00, 0x40, 0x00,
        0x00, 0xF0, 0x03, 0x7E, 0x09, 0xF7,
        0x00, 0xFF, 0x2F, 0x00,
    ];

    [Fact]
    public void Read_HandMadeStream_DecodesRunningStatusMetaAndSysex()
    {
        var file = SmfReader.Read(_handMade);

        Assert.Equal(0, file.Format);
        Assert.Equal(96, file.Division);
        var events = file.Tracks.Single().Events;
        Assert.Equal(7, events.Count);
        Assert.True(events[0].IsMeta(MidiEvent.MetaTempo));
        Assert.All(events.Skip(1).Take(4), e => Assert.Equal(0x90, e.Status));
        Assert.Equal(96, events[3].Tick);
        Assert.True(events[3].IsNoteOff);
        Assert.Equal(MidiEventKind.Sysex, events[5].Kind);
        Assert.Equal(new byte[] { 0x7E, 0x09, 0xF7 }, events[5].Data);
    }

    [Fact]
    public void Write_HandMadeStream_ReproducesIdenticalBytesWithRunningStatus()
    {
        var bytes = SmfWriter.ToBytes(SmfReader.Read(_handMade));

        Assert.Equal(_handMade, bytes);
    }

    [Fact]
    public void Write_WithoutRunningStatus_IsLongerButDecodesToSameEvents()
    {
        var file = SmfReader.Read(_handMade);
        var plain = SmfWriter.ToBytes(file, useRunningStatus: false);

        Assert.True(plain.Length > _handMade.Length);
        var again = SmfReader.Read(plain).Tracks.Single().Events;
        Assert.Equal(file.Tracks.Single().Events.Count, again.Count);
        Assert.All(again.Zip(file.Tracks.Single().Events), p => Assert.True(p.First.ContentEquals(p.Second)));
    }

    [Fact]
    public void RoundTrip_GeneratedMultiTrackSong_PreservesBytesAndModel()
    {
        var rng = new Random(1234);
        var items = Enumerable.Range(0, 200)
            .Select(i => SongBuilder.N(i * 120L, rng.Next(30, 90), rng.Next(1, 960), rng.Next(1, 128), rng.Next(0, 4)))
            .Append(SongBuilder.Cc(0, 7, 90))
            .Append(new MidiItem(ItemKind.ProgramChange, 0, 0, 41, 0))
            .ToArray();
        var song = SongBuilder.Song(SongBuilder.Track("Strings", items), SongBuilder.Track("Empty"));

        var bytes = SmfWriter.ToBytes(song.ToFile());
        var reread = SongModel.FromFile(SmfReader.Read(bytes));

        Assert.Equal(bytes, SmfWriter.ToBytes(reread.ToFile()));
        Assert.Equal(song.Tracks[0].Items, reread.Tracks[0].Items);
        Assert.Equal(song.Conductor, reread.Conductor);
    }

    [Fact]
    public void RoundTrip_ZeroVelocityOffsAndReleaseVelocity_KeepEventsIdentical()
    {
        MidiEvent[] events =
        [
            MidiEvent.NoteOn(0, 0, 60, 100),
            MidiEvent.NoteOn(480, 0, 60, 0),
            MidiEvent.NoteOn(480, 0, 64, 90),
            MidiEvent.NoteOff(960, 0, 64, 20),
            MidiEvent.EndOfTrack(960),
        ];
        var bytes = SmfWriter.ToBytes(new MidiFile(1, 480, [new MidiTrack(events)]));

        var song = SongModel.FromFile(SmfReader.Read(bytes));
        var written = SmfWriter.ToBytes(song.ToFile());

        Assert.Equal(bytes, written);
        var roundTripped = SmfReader.Read(written).Tracks.Single().Events;
        Assert.Equal(events.Length, roundTripped.Count);
        Assert.All(events.Zip(roundTripped), p => Assert.True(p.First.ContentEquals(p.Second)));
        Assert.Contains(song.Tracks.Single().Items, i => i.Key == 60 && i.ZeroVelocityOff && i.OffVelocity == 64);
        Assert.Contains(song.Tracks.Single().Items, i => i.Key == 64 && !i.ZeroVelocityOff && i.OffVelocity == 20);
    }

    [Fact]
    public void Read_SkipsUnknownChunks()
    {
        var song = SongBuilder.Song(SongBuilder.Track("A", SongBuilder.N(0, 60)));
        var bytes = SmfWriter.ToBytes(song.ToFile()).ToList();
        bytes.InsertRange(14, [(byte)'X', (byte)'F', (byte)'I', (byte)'H', 0, 0, 0, 2, 0xAA, 0xBB]);

        var file = SmfReader.Read(bytes.ToArray());

        Assert.Single(file.Tracks);
        Assert.Equal("A", file.Tracks[0].Name);
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[] { 0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 1, 0, 2, 1, 0xE0 })]
    public void Read_TruncatedOrMissingTracks_Throws(byte[] data)
    {
        Assert.Throws<MidiFormatException>(() => SmfReader.Read(data));
    }

    [Fact]
    public void Read_DataByteWithoutRunningStatus_Throws()
    {
        byte[] data = [0x4D, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, 0x4D, 0x54, 0x72, 0x6B, 0, 0, 0, 3, 0x00, 0x3C, 0x40];

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(data));
        Assert.Contains("running status", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, new byte[] { 0x00 })]
    [InlineData(127, new byte[] { 0x7F })]
    [InlineData(128, new byte[] { 0x81, 0x00 })]
    [InlineData(0x3FFF, new byte[] { 0xFF, 0x7F })]
    [InlineData(0x0FFFFFFF, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F })]
    public void VariableLength_EncodesAndDecodesSpecExamples(int value, byte[] expected)
    {
        using var ms = new MemoryStream();
        VariableLength.Write(ms, value);
        Assert.Equal(expected, ms.ToArray());

        var pos = 0;
        Assert.Equal(value, VariableLength.Read(expected, ref pos));
        Assert.Equal(expected.Length, pos);
    }

    [Fact]
    public void Format0_SplitsByChannelAndFlattensBack()
    {
        var song = new SongModel(0, 96, [MidiItem.Tempo(0, 600_000)],
        [
            new TrackModel(null, [SongBuilder.N(0, 60, 96, 100, 0), SongBuilder.N(0, 36, 96, 90, 9)], [], 96),
        ]);

        var file = song.ToFile();
        Assert.Single(file.Tracks);
        var reread = SongModel.FromFile(file);

        Assert.Equal(3, reread.Tracks.Count);
        Assert.Equal("channel 1", reread.Tracks[1].Label(1));
        Assert.Equal("channel 10", reread.Tracks[2].Label(2));
        Assert.Equal(600_000, reread.Conductor.Single().Value);
    }
}
