namespace MidiDiffMerge.Tests;

public sealed class SmfReaderRobustnessTests : IDisposable
{
    private static readonly byte[] EndOfTrack = [0x00, 0xFF, 0x2F, 0x00];

    private readonly string _dir = Directory.CreateTempSubdirectory("mididiff-robustness-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static byte[] Ascii(string text) => text.Select(c => (byte)c).ToArray();

    private static byte[] BigEndian32(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static byte[] LittleEndian32(uint value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];

    private static byte[] Header(int trackCount, int division = 96) =>
        [.. Ascii("MThd"), 0, 0, 0, 6, 0, 1, 0, (byte)trackCount, (byte)(division >> 8), (byte)division];

    private static byte[] Chunk(string id, byte[] body) => [.. Ascii(id), .. BigEndian32((uint)body.Length), .. body];

    private static byte[] MTrk(params byte[] events) => Chunk("MTrk", events);

    private static byte[] Smf(params byte[][] chunks) => [.. Header(chunks.Length), .. chunks.SelectMany(c => c)];

    private static byte[] RiffChunk(string id, byte[] payload)
    {
        var pad = payload.Length % 2;
        return [.. Ascii(id), .. LittleEndian32((uint)payload.Length), .. payload, .. new byte[pad]];
    }

    private static byte[] Riff(string formType, params byte[][] chunks)
    {
        var body = Ascii(formType).Concat(chunks.SelectMany(c => c)).ToArray();
        return [.. Ascii("RIFF"), .. LittleEndian32((uint)body.Length), .. body];
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(int.MaxValue - 7)]
    [InlineData(int.MinValue)]
    public void Read_HeaderChunkLengthOverflowingFile_ThrowsFormatException(int declaredLength)
    {
        byte[] bytes =
        [
            .. Ascii("MThd"),
            .. BigEndian32(unchecked((uint)declaredLength)),
            0, 1, 0, 1, 0, 96,
            .. MTrk(EndOfTrack),
        ];

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Equal("Invalid MThd chunk length.", ex.Message);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0x100)]
    public void Read_TrackChunkLengthLargerThanFile_Throws(int declaredLength)
    {
        byte[] bytes =
        [
            .. Header(1),
            .. Ascii("MTrk"),
            .. BigEndian32(unchecked((uint)declaredLength)),
            .. EndOfTrack,
        ];

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Equal("Chunk length exceeds file size.", ex.Message);
    }

    [Fact]
    public void Read_MetaLengthRunsPastChunk_ThrowsEvenWhenFileContinues()
    {
        // The meta claims 16 payload bytes but the chunk holds 3. A second valid track follows,
        // so the bytes exist in the file and only the per-track bound catches the overrun.
        var bytes = Smf(
            MTrk(0x00, 0xFF, 0x03, 0x10, 0x41, 0x42, 0x43),
            MTrk(EndOfTrack));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Equal("Event length exceeds track size.", ex.Message);
    }

    [Fact]
    public void Read_FiveByteVariableLengthDelta_Throws()
    {
        var bytes = Smf(MTrk(0x80, 0x80, 0x80, 0x80, 0x00, 0xFF, 0x2F, 0x00));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Equal("Variable-length value is longer than 4 bytes.", ex.Message);
    }

    [Fact]
    public void Read_FourByteVariableLengthDelta_IsAcceptedAtMaximum()
    {
        var bytes = Smf(MTrk(0xFF, 0xFF, 0xFF, 0x7F, 0xFF, 0x2F, 0x00));

        var file = SmfReader.Read(bytes);

        Assert.Equal(0x0FFFFFFF, file.Tracks.Single().Events.Single().Tick);
    }

    [Fact]
    public void Read_DataByteAfterChannelEvent_UsesRunningStatus()
    {
        // Control case for the cancellation tests below: without a meta or sysex in between, the data byte is valid.
        var bytes = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x00, 0x3E, 0x64, 0x00, 0xFF, 0x2F, 0x00));

        var events = SmfReader.Read(bytes).Tracks.Single().Events;

        Assert.Equal(0x90, events[1].Status);
        Assert.Equal(new byte[] { 0x3E, 0x64 }, events[1].Data);
    }

    [Fact]
    public void Read_DataByteAfterMeta_ThrowsBecauseMetaCancelsRunningStatus()
    {
        var bytes = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x00, 0xFF, 0x03, 0x00, 0x00, 0x3E, 0x64, 0x00, 0xFF, 0x2F, 0x00));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Contains("without running status", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_DataByteAfterSysex_ThrowsBecauseSysexCancelsRunningStatus()
    {
        var bytes = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x00, 0xF0, 0x03, 0x7E, 0x09, 0xF7, 0x00, 0x3E, 0x64, 0x00, 0xFF, 0x2F, 0x00));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Contains("without running status", ex.Message, StringComparison.Ordinal);
    }

    public static TheoryData<byte> SystemMessageStatuses()
    {
        // 0xF0 and 0xF7 are sysex starts and escapes, which SMF allows, so they are not in this set.
        var data = new TheoryData<byte>();
        for (var status = 0xF1; status <= 0xFE; status++)
        {
            if (status != 0xF7)
            {
                data.Add((byte)status);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SystemMessageStatuses))]
    public void Read_SystemMessageStatusInTrack_Throws(byte status)
    {
        // Preceded by a running-status note so the status byte is the one being rejected, not a data byte.
        var bytes = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x00, status, 0x00, 0xFF, 0x2F, 0x00));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(bytes));

        Assert.Contains($"System message 0x{status:X2}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_MissingEndOfTrack_ParsesEventsWithoutEndOfTrack()
    {
        var bytes = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x60, 0x80, 0x3C, 0x40));

        var events = SmfReader.Read(bytes).Tracks.Single().Events;

        Assert.Equal(2, events.Count);
        Assert.DoesNotContain(events, e => e.IsMeta(MidiEvent.MetaEndOfTrack));
        Assert.Equal(96, events[1].Tick);
    }

    [Fact]
    public void Read_BytesAfterEndOfTrackInsideChunk_AreIgnored()
    {
        // 0xF1 after the end-of-track would be rejected if it were parsed.
        var bytes = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x60, 0xFF, 0x2F, 0x00, 0x00, 0xF1, 0x00));

        var events = SmfReader.Read(bytes).Tracks.Single().Events;

        Assert.Equal(2, events.Count);
        Assert.True(events[^1].IsMeta(MidiEvent.MetaEndOfTrack));
        Assert.Equal(96, events[^1].Tick);
    }

    [Fact]
    public void Read_RmidWrapped_ReadsEmbeddedSmf()
    {
        var smf = Smf(MTrk(0x00, 0x90, 0x3C, 0x64, 0x60, 0x80, 0x3C, 0x40, 0x00, 0xFF, 0x2F, 0x00));
        var rmid = Riff("RMID", RiffChunk("junk", [1, 2, 3]), RiffChunk("data", smf));

        var expected = SmfReader.Read(smf);
        var file = SmfReader.Read(rmid);

        Assert.Equal(expected.Format, file.Format);
        Assert.Equal(expected.Division, file.Division);
        Assert.Equal(expected.Tracks.Single().Events.Count, file.Tracks.Single().Events.Count);
        Assert.All(
            expected.Tracks.Single().Events.Zip(file.Tracks.Single().Events),
            pair => Assert.True(pair.First.ContentEquals(pair.Second)));
    }

    [Fact]
    public void ReadFile_RmidFile_ReadsEmbeddedSmf()
    {
        var path = Path.Combine(_dir, "song.rmi");
        File.WriteAllBytes(path, Riff("RMID", RiffChunk("data", Smf(MTrk(EndOfTrack)))));

        var file = SmfReader.ReadFile(path);

        Assert.Single(file.Tracks);
    }

    [Fact]
    public void Read_RmidWithoutDataChunk_Throws()
    {
        var rmid = Riff("RMID", RiffChunk("junk", [1, 2, 3]));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(rmid));

        Assert.Equal("RMID file has no data chunk.", ex.Message);
    }

    [Fact]
    public void Read_RmidDataChunkLengthPastFile_Throws()
    {
        byte[] rmid =
        [
            .. Ascii("RIFF"), 0x10, 0, 0, 0,
            .. Ascii("RMID"),
            .. Ascii("data"), 0x40, 0, 0, 0,
            .. Header(1),
        ];

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(rmid));

        Assert.Equal("RIFF chunk length exceeds file size.", ex.Message);
    }

    [Fact]
    public void Read_RiffWithOtherFormType_Throws()
    {
        var wave = Riff("WAVE", RiffChunk("data", Smf(MTrk(EndOfTrack))));

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.Read(wave));

        Assert.Equal("RIFF container is not an RMID file.", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task Fuzz_MutatedValidFiles_OnlyEverThrowMidiFormatException()
    {
        var failures = await Task.Run(MutateValidFileAndCollectUnexpectedExceptions);

        Assert.Empty(failures);
    }

    private static List<string> MutateValidFileAndCollectUnexpectedExceptions()
    {
        const int Iterations = 2000;
        var rng = new Random(20261211);
        byte[] boundaryValues = [0x00, 0x7F, 0x80, 0xFF];
        var items = Enumerable.Range(0, 60)
            .Select(i => SongBuilder.N(i * 120L, rng.Next(30, 90), rng.Next(1, 960), rng.Next(1, 128), rng.Next(0, 4)))
            .Append(SongBuilder.Cc(0, 7, 90))
            .Append(new MidiItem(ItemKind.ProgramChange, 0, 0, 41, 0))
            .ToArray();
        var song = SongBuilder.Song(SongBuilder.Track("Strings", items), SongBuilder.Track("Empty"));
        var valid = SmfWriter.ToBytes(song.ToFile());

        var failures = new List<string>();
        for (var i = 0; i < Iterations; i++)
        {
            var mutated = (byte[])valid.Clone();
            var flips = rng.Next(1, 5);
            for (var f = 0; f < flips; f++)
            {
                var at = rng.Next(mutated.Length);
                // Half the flips write a boundary value, which is what reaches length and delta fields.
                mutated[at] = rng.Next(2) == 0
                    ? boundaryValues[rng.Next(boundaryValues.Length)]
                    : (byte)(mutated[at] ^ rng.Next(1, 256));
            }

            try
            {
                SmfReader.Read(mutated);
            }
            catch (MidiFormatException)
            {
            }
            catch (Exception ex)
            {
                failures.Add($"iteration {i}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return failures;
    }
}
