using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public sealed class SmfReaderLimitsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mididiff-limit-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static byte[] ValidBytes() => SmfWriter.ToBytes(Song(Track("A", N(0, 60))).ToFile());

    [Fact]
    public void ReadFile_WithinLimit_ReadsFile()
    {
        var path = Path.Combine(_dir, "ok.mid");
        File.WriteAllBytes(path, ValidBytes());

        var file = SmfReader.ReadFile(path, SmfReader.DefaultMaxFileBytes);

        Assert.Single(file.Tracks);
    }

    [Fact]
    public void ReadFile_LargerThanLimit_ThrowsFormatExceptionMentioningLimit()
    {
        var path = Path.Combine(_dir, "big.mid");
        File.WriteAllBytes(path, ValidBytes());

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.ReadFile(path, 20));

        Assert.Contains("limit", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFile_NotMidi_FailsOnHeaderWithoutReadingWholeFile()
    {
        var path = Path.Combine(_dir, "zeros.mid");
        File.WriteAllBytes(path, new byte[5 * 1024 * 1024]);

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.ReadFile(path));

        Assert.Equal("Missing MThd header chunk.", ex.Message);
    }

    [Fact]
    public void ReadFile_ShorterThanHeader_Throws()
    {
        var path = Path.Combine(_dir, "short.mid");
        File.WriteAllBytes(path, [1, 2, 3]);

        var ex = Assert.Throws<MidiFormatException>(() => SmfReader.ReadFile(path));

        Assert.Equal("Missing MThd header chunk.", ex.Message);
    }

    [Fact]
    public void ReadFile_MissingFile_ThrowsFileNotFound()
    {
        var path = Path.Combine(_dir, "missing.mid");

        Assert.Throws<FileNotFoundException>(() => SmfReader.ReadFile(path));
    }

    [Fact]
    public void ReadStream_NonSeekableStream_Works()
    {
        using var inner = new MemoryStream(ValidBytes());
        using var stream = new NonSeekableStream(inner);

        var file = SmfReader.Read(stream, SmfReader.DefaultMaxFileBytes);

        Assert.Single(file.Tracks);
    }

    [Fact]
    public void ReadStream_ExceedsLimit_Throws()
    {
        var stream = new EndlessZeroStream();

        Assert.Throws<MidiFormatException>(() => SmfReader.Read(stream, 1_000_000));

        Assert.True(stream.BytesRead < 1_200_000, $"Read {stream.BytesRead} bytes.");
    }

    [Fact]
    public void Read_MaxBytesBelowHeaderSize_ThrowsArgumentOutOfRange()
    {
        using var stream = new MemoryStream(ValidBytes());

        Assert.Throws<ArgumentOutOfRangeException>(() => SmfReader.Read(stream, 13));
    }

    /// <summary>Hides Length and Position, so only sequential reads are possible.</summary>
    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Yields zero bytes forever and counts how many were requested-and-returned.</summary>
    private sealed class EndlessZeroStream : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            BytesRead += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
