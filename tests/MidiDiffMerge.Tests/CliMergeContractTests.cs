using System.Globalization;
using MidiDiffMerge.Cli;
using static MidiDiffMerge.Tests.SongBuilder;

namespace MidiDiffMerge.Tests;

public sealed class CliMergeContractTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mididiff-merge-").FullName;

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
    public void Merge_Conflict_DefaultReportPathNextToOutput()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60, velocity: 1))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60, velocity: 2))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, _) = Run(null, "merge", b, o, t, "-o", output);

        Assert.Equal(1, code);
        Assert.True(File.Exists(output + ".conflicts.txt"));
    }

    [Fact]
    public void Merge_Conflict_ReportDash_WritesReportToStderrAndNoFile()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60, velocity: 1))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60, velocity: 2))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, err) = Run(null, "merge", b, o, t, "-o", output, "--report", "-");

        Assert.Equal(1, code);
        Assert.Contains("<<<", err, StringComparison.Ordinal);
        Assert.False(File.Exists(output + ".conflicts.txt"));
    }

    [Fact]
    public void Merge_Conflict_CustomReportPath()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60, velocity: 1))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60, velocity: 2))));
        var output = Path.Combine(_dir, "out.mid");
        var report = Path.Combine(_dir, "custom-report.txt");

        var (code, _, err) = Run(null, "merge", b, o, t, "-o", output, "--report", report);

        Assert.Equal(1, code);
        Assert.Contains("<<< Piano 1:1", File.ReadAllText(report), StringComparison.Ordinal);
        Assert.False(File.Exists(output + ".conflicts.txt"));
        Assert.Contains("report written to " + report, err, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_Conflict_SummaryLineOnStderr_UsesInvariantNumbers()
    {
        // 1000 separate conflicting notes (the 100-tick length leaves gaps, so regions do not coalesce).
        // Under a German culture 1000 would print as "1.000" if formatted with the current culture.
        var baseNotes = Enumerable.Range(0, 1000).Select(i => N(i * 480L, 60, 100)).ToArray();
        var oursNotes = Enumerable.Range(0, 1000).Select(i => N(i * 480L, 60, 100, velocity: 1)).ToArray();
        var theirsNotes = Enumerable.Range(0, 1000).Select(i => N(i * 480L, 60, 100, velocity: 2)).ToArray();
        var b = Write("base.mid", Song(Track("Piano", baseNotes)));
        var o = Write("ours.mid", Song(Track("Piano", oursNotes)));
        var t = Write("theirs.mid", Song(Track("Piano", theirsNotes)));
        var output = Path.Combine(_dir, "out.mid");
        var reportPath = output + ".conflicts.txt";

        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var (code, _, err) = Run(null, "merge", b, o, t, "-o", output);

            Assert.Equal(1, code);
            Assert.Contains("1000 conflict region(s), ours kept; report written to " + reportPath, err, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Merge_Clean_DoesNotCreateReportFile()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60), N(480, 62))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60), N(960, 64))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, text, _) = Run(null, "merge", b, o, t, "-o", output);

        Assert.Equal(0, code);
        Assert.Contains("merged cleanly into " + output, text, StringComparison.Ordinal);
        Assert.False(File.Exists(output + ".conflicts.txt"));
    }

    [Fact]
    public void Merge_OutputEqualsOurs_OverwritesInPlace()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var ours = Write("ours.mid", Song(Track("Piano", N(0, 60))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60), N(480, 62))));

        var (code, _, _) = Run(null, "merge", b, ours, t, "-o", ours);

        Assert.Equal(0, code);
        var merged = SongModel.Load(ours).Tracks[0].Items;
        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, n => n.Key == 62);
    }

    [Fact]
    public void Merge_TwoFilesOnly_ExitsTwoWithUsage()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, err) = Run(null, "merge", b, o, "-o", output);

        Assert.Equal(2, code);
        Assert.Contains("usage", err, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Merge_MissingOutputOption_ExitsTwo()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60))));

        var (code, _, err) = Run(null, "merge", b, o, t);

        Assert.Equal(2, code);
        Assert.Contains("usage:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_MissingInputFile_ExitsTwoAndMentionsError()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60))));
        var missing = Path.Combine(_dir, "missing.mid");
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, err) = Run(null, "merge", b, o, missing, "-o", output);

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_DifferentDivisions_ExitsTwo()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60))));
        var t = Write("theirs.mid", new SongModel(1, 960, [MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2)],
            [Track("Piano", N(0, 60, 960))]));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, err) = Run(null, "merge", b, o, t, "-o", output);

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_ConflictStillWritesOursSideToOutput()
    {
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60, velocity: 1))));
        var t = Write("theirs.mid", Song(Track("Piano", N(0, 60, velocity: 2))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, _) = Run(null, "merge", b, o, t, "-o", output);

        Assert.Equal(1, code);
        var merged = SongModel.Load(output).Tracks[0].Items;
        Assert.Single(merged);
        Assert.Equal(1, merged[0].Value);
    }

    [Fact]
    public void Merge_QuantizeOption_IsHonoured()
    {
        // Theirs only jitters the existing note by 5 ticks; with a 1/16 grid (120 ticks) that is no change at all.
        var b = Write("base.mid", Song(Track("Piano", N(0, 60))));
        var o = Write("ours.mid", Song(Track("Piano", N(0, 60), N(480, 62))));
        var t = Write("theirs.mid", Song(Track("Piano", N(5, 60, 475))));
        var output = Path.Combine(_dir, "out.mid");

        var (code, _, _) = Run(null, "merge", "--quantize", "1/16", b, o, t, "-o", output);

        Assert.Equal(0, code);
        var first = SongModel.Load(output).Tracks[0].Items.Single(n => n.Key == 60);
        Assert.Equal(0, first.Tick);
        Assert.Equal(480, first.Duration);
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
