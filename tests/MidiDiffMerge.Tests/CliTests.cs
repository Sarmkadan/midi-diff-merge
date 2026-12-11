using MidiDiffMerge.Cli;
using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mididiff-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, SongModel song)
    {
        var path = Path.Combine(_dir, name);
        SmfWriter.WriteFile(song.ToFile(), path);
        return path;
    }

    private static (int Code, string Out, string Err) Run(IGitRunner? git, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = CliApp.Run(args, stdout, stderr, git ?? new FakeGit());
        return (code, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void Diff_DifferentFiles_ExitsOneAndPrintsChanges()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));
        var b = Write("b.mid", Song(Track("Piano", N(0, 60), N(480, 62))));

        var (code, output, _) = Run(null, a, b);

        Assert.Equal(1, code);
        Assert.Contains("+ 1:2", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_JsonWithQuantize_TreatsJitterAsIdentical()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));
        var b = Write("b.mid", Song(Track("Piano", N(5, 60, 475))));

        var (code, output, _) = Run(null, "--json", "--quantize", "1/16", a, b);

        Assert.Equal(0, code);
        Assert.Contains("\"identical\": true", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_PositionsSeconds_PrintsSecondsFromStart()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));
        var b = Write("b.mid", Song(Track("Piano", N(0, 60), N(960, 62))));

        var (code, output, _) = Run(null, "--positions", "seconds", a, b);

        Assert.Equal(1, code);
        Assert.Contains("+ 1.000 s    note D4", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_PositionsUnknownValue_ExitsTwo()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));

        var (code, _, err) = Run(null, "--positions", "beats", a, a);

        Assert.Equal(2, code);
        Assert.Contains("invalid positions value 'beats'", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_Conflict_ExitsOneAndWritesReportAndOutput()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60, velocity: 1))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60, velocity: 2))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, _) = Run(null, "merge", b, o, t, "-o", output);

        Assert.Equal(1, code);
        Assert.True(File.Exists(output));
        var report = File.ReadAllText(output + ".conflicts.txt");
        Assert.Contains("<<< Piano 1:1", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_Clean_ExitsZero()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60), N(480, 62))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60), N(960, 64))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, _) = Run(null, "merge", b, o, t, "-o", output);

        Assert.Equal(0, code);
        Assert.Equal(3, SongModel.Load(output).Tracks[0].Items.Count);
    }

    [Fact]
    public void Diff_InvalidFile_ExitsTwo()
    {
        var bad = Path.Combine(_dir, "bad.mid");
        File.WriteAllBytes(bad, [1, 2, 3]);

        var (code, _, err) = Run(null, bad, bad);

        Assert.Equal(2, code);
        Assert.Contains("MThd", err, StringComparison.Ordinal);
    }

    [Fact]
    public void TextConv_PrintsCanonicalDump()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));

        var (code, output, _) = Run(null, "textconv", a);

        Assert.Equal(0, code);
        Assert.Contains("[Piano]", output, StringComparison.Ordinal);
        Assert.Contains("tempo 120 bpm", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TextConv_ValidFile_OutputUnchanged()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));

        var (code, output, err) = Run(null, "textconv", a);

        Assert.Equal(0, code);
        Assert.Contains("[Piano]", output, StringComparison.Ordinal);
        Assert.Contains("tempo 120 bpm", output, StringComparison.Ordinal);
        Assert.Empty(err);
    }

    [Fact]
    public void TextConv_InvalidFile_PrintsPlaceholderAndExitsZero()
    {
        var bad = Path.Combine(_dir, "bad.mid");
        File.WriteAllBytes(bad, [1, 2, 3]);

        var (code, output, err) = Run(null, "textconv", bad);

        Assert.Equal(0, code);
        Assert.StartsWith("unparseable MIDI file (3 bytes): ", output, StringComparison.Ordinal);
        Assert.Contains("MThd", output, StringComparison.Ordinal);
        var lines = output.Split('\n');
        Assert.StartsWith("sha256 039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81", lines[1], StringComparison.Ordinal);
        Assert.Contains("warning:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void TextConv_EmptyFile_PrintsPlaceholder()
    {
        var empty = Path.Combine(_dir, "empty.mid");
        File.WriteAllBytes(empty, []);

        var (code, output, _) = Run(null, "textconv", empty);

        Assert.Equal(0, code);
        Assert.StartsWith("unparseable MIDI file (0 bytes): ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TextConv_TwoDifferentBrokenFiles_ProduceDifferentOutput()
    {
        var a = Path.Combine(_dir, "a.mid");
        var b = Path.Combine(_dir, "b.mid");
        File.WriteAllBytes(a, [1, 2, 3]);
        File.WriteAllBytes(b, [1, 2, 4]);

        var (_, outA, _) = Run(null, "textconv", a);
        var (_, outB, _) = Run(null, "textconv", b);

        Assert.NotEqual(outA, outB);
    }

    [Fact]
    public void TextConv_TruncatedTrack_PrintsPlaceholder()
    {
        var valid = SmfWriter.ToBytes(Song(Track("Piano", N(0, 60))).ToFile());
        var truncated = Path.Combine(_dir, "truncated.mid");
        File.WriteAllBytes(truncated, valid[..^5]);

        var (code, output, err) = Run(null, "textconv", truncated);

        Assert.Equal(0, code);
        Assert.StartsWith("unparseable MIDI file ", output, StringComparison.Ordinal);
        Assert.Contains("warning:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void TextConv_MissingFile_StillExitsTwo()
    {
        var missing = Path.Combine(_dir, "missing.mid");

        var (code, output, _) = Run(null, "textconv", missing);

        Assert.Equal(2, code);
        Assert.Empty(output);
    }

    [Fact]
    public void Version_PrintsNameAndSemanticVersion()
    {
        var (code, output, _) = Run(null, "--version");

        Assert.Equal(0, code);
        Assert.Matches(@"^mididiff \d+\.\d+\.\d+", output);
        Assert.DoesNotContain('+', output);
    }

    [Fact]
    public void Help_AfterSubcommand_PrintsUsageAndExitsZero()
    {
        var (code, output, _) = Run(null, "merge", "--help");

        Assert.Equal(0, code);
        Assert.Contains("usage:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Help_AfterFileArgument_PrintsUsage()
    {
        var (code, output, _) = Run(null, "a.mid", "-h");

        Assert.Equal(0, code);
        Assert.Contains("usage:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void NoArguments_PrintsUsageToStderrAndExitsTwo()
    {
        var (code, output, error) = Run(null);

        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.Contains("usage:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void UnexpectedException_IsReportedAsInternalErrorWithExitTwo()
    {
        var path = Write("a.mid", Song(Track("Piano", N(0, 60))));
        using var stdout = new ThrowingWriter();
        using var stderr = new StringWriter();

        var code = CliApp.Run(["textconv", path], stdout, stderr, new FakeGit());

        Assert.Equal(2, code);
        Assert.Contains("internal error: NotSupportedException", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void KnownError_StillUsesErrorPrefix()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));
        var b = Path.Combine(_dir, "garbage.mid");
        File.WriteAllText(b, "not a midi file");

        var (code, _, error) = Run(null, a, b);

        Assert.Equal(2, code);
        Assert.StartsWith("error: ", error, StringComparison.Ordinal);
    }

    [Fact]
    public void GitInstall_RegistersDriversAndWritesAttributesIdempotently()
    {
        var git = new FakeGit();

        var first = Run(git, "git-install", "--repo", _dir);
        var second = Run(git, "git-install", "--repo", _dir);

        Assert.Equal(0, first.Code);
        Assert.Equal(0, second.Code);
        Assert.Contains(git.Calls, c => c.Contains("merge.midi.driver") && c[^1].Contains("%O %A %B", StringComparison.Ordinal));
        var lines = File.ReadAllLines(Path.Combine(_dir, ".gitattributes"));
        Assert.Equal(GitInstaller.AttributeLines, lines);
    }

    [Theory]
    [InlineData("1/16", 480, 120)]
    [InlineData("1/4", 96, 96)]
    [InlineData("30", 480, 30)]
    [InlineData(null, 480, 0)]
    [InlineData("40", 0, 40)]
    public void ParseGrid_AcceptsTicksAndNoteValues(string? text, int ppq, long expected)
    {
        Assert.Equal(expected, ParsedArgs.ParseGrid(text, ppq));
    }

    [Fact]
    public void ParseGrid_NoteValueOnSmpteFile_ReportsClearError()
    {
        var ex = Assert.Throws<ArgumentException>(() => ParsedArgs.ParseGrid("1/16", 0));

        Assert.Contains("SMPTE", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_SameMusicDifferentDivision_ReportsOnlyHeader()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60), N(480, 62))));
        var b = Write("b.mid", new SongModel(1, 960, [MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2)],
            [Track("Piano", N(0, 60, 960), N(960, 62, 960))]));

        var (code, output, err) = Run(null, a, b);

        Assert.Equal(1, code);
        Assert.DoesNotContain("\n+ ", "\n" + output, StringComparison.Ordinal);
        Assert.DoesNotContain("\n- ", "\n" + output, StringComparison.Ordinal);
        Assert.Contains("division 480 -> 960", output, StringComparison.Ordinal);
        Assert.Contains("compared at 960", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_DifferentDivision_RealChangeIsReportedOnce()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60), N(480, 62))));
        var b = Write("b.mid", new SongModel(1, 960, [MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2)],
            [Track("Piano", N(0, 60, 960, velocity: 90), N(960, 62, 960))]));

        var (code, output, _) = Run(null, a, b);

        Assert.Equal(1, code);
        Assert.Single(output.Split('\n'), l => l.StartsWith("~ ", StringComparison.Ordinal));
    }

    [Fact]
    public void Diff_Divisions480And96_UseLcm480()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60), N(480, 62))));
        var b = Write("b.mid", new SongModel(1, 96, [MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2)],
            [Track("Piano", N(0, 60, 96), N(96, 62, 96))]));

        var (code, output, err) = Run(null, a, b);

        Assert.Equal(1, code);
        Assert.Contains("compared at 480", err, StringComparison.Ordinal);
        Assert.Contains("division 480 -> 96", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_UnknownShortOption_ExitsTwoWithMessage()
    {
        var a = Write("a.mid", Song(Track("Piano", N(0, 60))));
        var b = Write("b.mid", Song(Track("Piano", N(0, 60))));

        var (code, _, err) = Run(null, "-q", a, b);

        Assert.Equal(2, code);
        Assert.Contains("unknown option -q", err, StringComparison.Ordinal);
    }

    private sealed class ThrowingWriter : TextWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void Write(char value) => throw new NotSupportedException("stdout is closed");

        public override void Write(string? value) => throw new NotSupportedException("stdout is closed");
    }

    private sealed class FakeGit : IGitRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public int Run(string workingDirectory, IReadOnlyList<string> arguments)
        {
            Calls.Add(arguments);
            return 0;
        }
    }
}
