using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;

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
          --version                 print the version and exit
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, IGitRunner git)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            if (args.Length == 0)
            {
                stderr.WriteLine(Usage);
                return 2;
            }

            if (HasHelpFlag(args))
            {
                stdout.WriteLine(Usage);
                return 0;
            }

            if (args[0] is "--version" or "-V")
            {
                stdout.WriteLine("mididiff " + ToolVersion());
                return 0;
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
        catch (Exception ex)
        {
            // Anything else would abort the host (exit 134 / 0xE0434352), which git reads as a crashed driver.
            stderr.WriteLine($"internal error: {ex.GetType().Name}: {ex.Message}");
            if (Environment.GetEnvironmentVariable("MIDIDIFF_DEBUG") == "1")
            {
                stderr.WriteLine(ex.StackTrace);
            }

            return 2;
        }
    }

    /// <summary>
    /// True when <c>-h</c> or <c>--help</c> appears anywhere before a literal <c>--</c> terminator.
    /// </summary>
    private static bool HasHelpFlag(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg == "--")
            {
                return false;
            }

            if (arg is "-h" or "--help")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The assembly's informational version without build metadata (the part from '+' onwards), e.g. "0.1.0".
    /// </summary>
    private static string ToolVersion()
    {
        var assembly = typeof(CliApp).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus >= 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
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
        if (left.Smpte is not null || right.Smpte is not null || left.Division == right.Division)
        {
            var same = MidiDiff.Compare(left, right, parsed.Options(left.TicksPerQuarter));
            stdout.Write(parsed.Json
                ? ReportFormatter.FormatJson(same, parsed.Positions) + "\n"
                : ReportFormatter.FormatText(same, parsed.Files[0], parsed.Files[1], parsed.Positions));
            return same.IsEmpty ? 0 : 1;
        }

        // Different resolutions describe the same music at different tick numbers, so compare on one grid.
        // The files are still not byte-identical in their headers, so the result is never exit 0.
        var common = CommonDivision(left.Division, right.Division);
        var tolerances = parsed.OnsetTolerance != 0 || parsed.DurationTolerance != 0;
        stderr.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"note: divisions differ ({left.Division} vs {right.Division}); compared at {common} ticks per quarter{(tolerances ? "; tolerances are in ticks at that resolution" : "")}"));
        var rescaled = MidiDiff.Compare(left.Rescale(common), right.Rescale(common), parsed.Options(common));
        if (parsed.Json)
        {
            stdout.Write(ReportFormatter.FormatJson(rescaled, parsed.Positions) + "\n");
        }
        else
        {
            stdout.Write(ReportFormatter.FormatText(rescaled, parsed.Files[0], parsed.Files[1], parsed.Positions));
            if (rescaled.IsEmpty)
            {
                stdout.Write(string.Create(CultureInfo.InvariantCulture, $"header: division {left.Division} -> {right.Division}\n"));
            }
        }

        return 1;
    }

    /// <summary>
    /// Least common multiple of two PPQ resolutions when it fits the 15-bit division field, otherwise the larger one.
    /// </summary>
    private static int CommonDivision(int a, int b)
    {
        long x = a;
        long y = b;
        while (y != 0)
        {
            (x, y) = (y, x % y);
        }

        var lcm = (long)a / x * b;
        return lcm <= 0x7FFF ? (int)lcm : Math.Max(a, b);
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

        // git aborts the whole log/show/diff when a textconv exits non-zero, so an unparseable blob
        // becomes a placeholder: its length and SHA-256 keep different broken contents distinct.
        var bytes = File.ReadAllBytes(args[0]);
        try
        {
            stdout.Write(ReportFormatter.Dump(SongModel.FromFile(SmfReader.Read(bytes))));
        }
        catch (MidiFormatException ex)
        {
            stderr.WriteLine($"warning: {args[0]}: {ex.Message}");
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var length = bytes.Length.ToString(CultureInfo.InvariantCulture);
            stdout.Write($"unparseable MIDI file ({length} bytes): {ex.Message}\nsha256 {hash}\n");
        }
        return 0;
    }
}
