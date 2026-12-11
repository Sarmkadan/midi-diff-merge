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
        var endOfOptions = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (endOfOptions || !IsOption(arg))
            {
                result.Files.Add(arg);
                continue;
            }

            if (arg == "--")
            {
                endOfOptions = true;
                continue;
            }

            var name = arg;
            string? inline = null;
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var equals = arg.IndexOf('=', StringComparison.Ordinal);
                if (equals >= 0)
                {
                    name = arg[..equals];
                    inline = arg[(equals + 1)..];
                }
            }

            switch (name)
            {
                case "--json":
                    if (inline != null)
                    {
                        throw new ArgumentException("option --json takes no value");
                    }

                    result.Json = true;
                    break;
                case "-o":
                case "--output":
                    result.Output = Once(result.Output, name, Value(args, ref i, name, inline));
                    break;
                case "--report":
                    result.Report = Once(result.Report, name, Value(args, ref i, name, inline));
                    break;
                case "--quantize":
                    result.Quantize = Once(result.Quantize, name, Value(args, ref i, name, inline));
                    break;
                case "--positions":
                    result.Positions = ParsePositions(Value(args, ref i, name, inline));
                    break;
                case "--onset-tolerance":
                    result.OnsetTolerance = Number(args, ref i, name, inline, int.MaxValue);
                    break;
                case "--duration-tolerance":
                    result.DurationTolerance = Number(args, ref i, name, inline, int.MaxValue);
                    break;
                case "--velocity-tolerance":
                    result.VelocityTolerance = Velocity(args, ref i, name, inline);
                    break;
                default:
                    throw new ArgumentException($"unknown option {arg}");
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

    private static bool IsOption(string arg) => arg.Length > 1 && arg[0] == '-';

    private static string Once(string? current, string name, string value)
    {
        if (current != null)
        {
            throw new ArgumentException($"option {name} given more than once");
        }

        return value;
    }

    private static string Value(IReadOnlyList<string> args, ref int i, string name, string? inline)
    {
        if (inline != null)
        {
            if (inline.Length == 0)
            {
                throw new ArgumentException($"option {name} needs a value");
            }

            return inline;
        }

        if (i + 1 >= args.Count || IsOption(args[i + 1]))
        {
            throw new ArgumentException($"option {name} needs a value");
        }

        return args[++i];
    }

    private static long Number(IReadOnlyList<string> args, ref int i, string name, string? inline, long max)
    {
        var text = Value(args, ref i, name, inline);
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            throw new ArgumentException($"option {name} needs a non-negative integer");
        }

        if (value > max)
        {
            throw new ArgumentException($"option {name} is too large");
        }

        return value;
    }

    private static int Velocity(IReadOnlyList<string> args, ref int i, string name, string? inline)
    {
        var value = Number(args, ref i, name, inline, long.MaxValue);
        if (value > 127)
        {
            throw new ArgumentException($"option {name} must be between 0 and 127");
        }

        return (int)value;
    }
}
