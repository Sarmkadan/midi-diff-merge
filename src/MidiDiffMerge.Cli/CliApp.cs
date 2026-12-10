using System.Globalization;

namespace MidiDiffMerge.Cli;

/// <summary>
/// Command-line entry point. Exit codes: diff 0 = identical, 1 = different; merge 0 = clean, 1 = conflicts; 2 = usage or file error.
/// </summary>
public static class CliApp
{
    public const string Usage = """
        usage:
          mididiff [options] a.mid b.mid          semantic diff (exit 1 when different)
          mididiff merge [options] base ours theirs -o out.mid [--report file|-]
          midimerge [options] base ours theirs -o out.mid
          mididiff textconv file.mid              canonical text dump for git diff
          mididiff git-install [--global] [--repo dir]

        options:
          --json                    machine-readable diff output
          --quantize <ticks|1/N>    snap onsets and lengths to a grid before comparing
          --positions <bars|seconds>  position labels: bar:beat (default) or seconds from the start
          --onset-tolerance <t>     ticks two onsets may differ and still match
          --duration-tolerance <t>  ticks a length may differ without a change
          --velocity-tolerance <v>  velocity difference ignored
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, IGitRunner git)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help")
            {
                stdout.WriteLine(Usage);
                return args.Length == 0 ? 2 : 0;
            }

            return args[0] switch
            {
                "merge" => Merge(args[1..], stdout, stderr),
                "textconv" => TextConv(args[1..], stdout, stderr),
                "git-install" => new GitInstaller(git).Run(args[1..], stdout, stderr),
                _ => Diff(args, stdout, stderr),
            };
        }
        catch (Exception ex) when (ex is MidiFormatException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            stderr.WriteLine("error: " + ex.Message);
            return 2;
        }
    }

    private static int Diff(string[] args, TextWriter stdout, TextWriter stderr)
    {
        var parsed = ParsedArgs.Parse(args);
        if (parsed.Files.Count != 2)
        {
            stderr.WriteLine(Usage);
            return 2;
        }

        var left = SongModel.Load(parsed.Files[0]);
        var right = SongModel.Load(parsed.Files[1]);
        var diff = MidiDiff.Compare(left, right, parsed.Options(left.TicksPerQuarter));
        stdout.Write(parsed.Json
            ? ReportFormatter.FormatJson(diff, parsed.Positions) + "\n"
            : ReportFormatter.FormatText(diff, parsed.Files[0], parsed.Files[1], parsed.Positions));
        return diff.IsEmpty ? 0 : 1;
    }

    private static int Merge(string[] args, TextWriter stdout, TextWriter stderr)
    {
        var parsed = ParsedArgs.Parse(args);
        if (parsed.Files.Count != 3 || parsed.Output is null)
        {
            stderr.WriteLine(Usage);
            return 2;
        }

        var baseSong = SongModel.Load(parsed.Files[0]);
        var ours = SongModel.Load(parsed.Files[1]);
        var theirs = SongModel.Load(parsed.Files[2]);
        var result = new ThreeWayMerger(parsed.Options(ours.TicksPerQuarter)).Merge(baseSong, ours, theirs);
        SmfWriter.WriteFile(result.Merged.ToFile(), parsed.Output);

        if (!result.HasConflicts)
        {
            stdout.WriteLine("merged cleanly into " + parsed.Output);
            return 0;
        }

        var report = ReportFormatter.FormatConflicts(result, result.Merged.TempoMap, parsed.Positions);
        var reportPath = parsed.Report ?? parsed.Output + ".conflicts.txt";
        if (reportPath == "-")
        {
            stderr.Write(report);
        }
        else
        {
            File.WriteAllText(reportPath, report);
            stderr.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{result.Conflicts.Count} conflict region(s), ours kept; report written to {reportPath}"));
        }

        return 1;
    }

    private static int TextConv(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length != 1)
        {
            stderr.WriteLine(Usage);
            return 2;
        }

        stdout.Write(ReportFormatter.Dump(SongModel.Load(args[0])));
        return 0;
    }
}
