using System.Globalization;

namespace MidiDiffMerge.Cli;

/// <summary>
/// Parsed shared options of the diff and merge commands.
/// </summary>
public sealed class ParsedArgs
{
    public List<string> Files { get; } = [];

    public bool Json { get; private set; }

    public string? Output { get; private set; }

    public string? Report { get; private set; }

    public string? Quantize { get; private set; }

    public ReportFormatter.PositionStyle Positions { get; private set; } = ReportFormatter.PositionStyle.BarBeat;

    public long OnsetTolerance { get; private set; }

    public long DurationTolerance { get; private set; }

    public int VelocityTolerance { get; private set; }

    public static ParsedArgs Parse(IReadOnlyList<string> args)
    {
        var result = new ParsedArgs();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--json":
                    result.Json = true;
                    break;
                case "-o":
                case "--output":
                    result.Output = Value(args, ref i);
                    break;
                case "--report":
                    result.Report = Value(args, ref i);
                    break;
                case "--quantize":
                    result.Quantize = Value(args, ref i);
                    break;
                case "--positions":
                    result.Positions = ParsePositions(Value(args, ref i));
                    break;
                case "--onset-tolerance":
                    result.OnsetTolerance = Number(args, ref i);
                    break;
                case "--duration-tolerance":
                    result.DurationTolerance = Number(args, ref i);
                    break;
                case "--velocity-tolerance":
                    result.VelocityTolerance = (int)Number(args, ref i);
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"unknown option {arg}");
                    }

                    result.Files.Add(arg);
                    break;
            }
        }

        return result;
    }

    public DiffOptions Options(int ticksPerQuarter) => new()
    {
        Quantize = ParseGrid(Quantize, ticksPerQuarter),
        OnsetTolerance = OnsetTolerance,
        DurationTolerance = DurationTolerance,
        VelocityTolerance = VelocityTolerance,
    };

    /// <summary>
    /// Parses a grid given as ticks ("120") or as a note value ("1/16", relative to a whole note).
    /// Note values need <paramref name="ticksPerQuarter"/> above zero, so they throw for SMPTE files (pass 0).
    /// </summary>
    public static long ParseGrid(string? text, int ticksPerQuarter)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var slash = text.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 &&
            long.TryParse(text[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out var num) &&
            long.TryParse(text[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var den) && den > 0)
        {
            if (ticksPerQuarter <= 0)
            {
                throw new ArgumentException($"note-value grid '{text}' needs quarter-note timing, but this file uses SMPTE timing; give the grid in ticks instead");
            }

            return Math.Max(1, ticksPerQuarter * 4L * num / den);
        }

        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
        {
            return ticks;
        }

        throw new ArgumentException($"invalid quantize value '{text}'");
    }

    private static ReportFormatter.PositionStyle ParsePositions(string text) => text switch
    {
        "bars" => ReportFormatter.PositionStyle.BarBeat,
        "seconds" => ReportFormatter.PositionStyle.Seconds,
        _ => throw new ArgumentException($"invalid positions value '{text}'; use bars or seconds"),
    };

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count)
        {
            throw new ArgumentException($"option {args[i]} needs a value");
        }

        return args[++i];
    }

    private static long Number(IReadOnlyList<string> args, ref int i)
    {
        var name = args[i];
        var text = Value(args, ref i);
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            throw new ArgumentException($"option {name} needs a non-negative integer");
        }

        return value;
    }
}
