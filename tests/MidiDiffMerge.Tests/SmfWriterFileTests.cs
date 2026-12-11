using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public sealed class SmfWriterFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mididiff-writer-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static MidiFile SmallSong() => Song(Track("Piano", N(0, 60))).ToFile();

    private bool HasTempFiles() => Directory.EnumerateFiles(_dir, "*.tmp").Any();

    [Fact]
    public void WriteFile_NewFile_WritesReadableSmf()
    {
        var path = Path.Combine(_dir, "new.mid");

        SmfWriter.WriteFile(SmallSong(), path);

        var read = SmfReader.ReadFile(path);
        Assert.Single(read.Tracks);
    }

    [Fact]
    public void WriteFile_ExistingFile_IsReplacedCompletely()
    {
        var path = Path.Combine(_dir, "existing.mid");
        File.WriteAllBytes(path, new byte[10_000]);
        var file = SmallSong();

        SmfWriter.WriteFile(file, path);

        var expected = SmfWriter.ToBytes(file);
        Assert.Equal(expected.Length, new FileInfo(path).Length);
        Assert.Equal(expected, File.ReadAllBytes(path));
    }

    [Fact]
    public void WriteFile_LeavesNoTemporaryFiles()
    {
        var path = Path.Combine(_dir, "clean.mid");

        SmfWriter.WriteFile(SmallSong(), path);

        Assert.Equal([path], Directory.EnumerateFiles(_dir));
    }

    [Fact]
    public void WriteFile_EncodingFails_KeepsExistingFileUntouched()
    {
        var path = Path.Combine(_dir, "keep.mid");
        File.WriteAllBytes(path, [1, 2, 3]);
        var invalid = new MidiFile(0, 480, [new MidiTrack(), new MidiTrack()]);

        Assert.Throws<InvalidOperationException>(() => SmfWriter.WriteFile(invalid, path));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
        Assert.False(HasTempFiles());
    }

    [Fact]
    public void WriteFile_TargetIsDirectory_ThrowsAndCleansUp()
    {
        var path = Path.Combine(_dir, "subdir");
        Directory.CreateDirectory(path);

        var ex = Assert.ThrowsAny<Exception>(() => SmfWriter.WriteFile(SmallSong(), path));

        Assert.True(ex is IOException or UnauthorizedAccessException, $"Unexpected exception type {ex.GetType()}.");
        Assert.False(HasTempFiles());
    }
}
