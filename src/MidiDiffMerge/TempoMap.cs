using System.Globalization;

namespace MidiDiffMerge;

public sealed record TempoChange(long Tick, int MicrosecondsPerQuarter)
{
    public double Bpm => 60_000_000.0 / MicrosecondsPerQuarter;
}

public sealed record TimeSignatureChange(long Tick, int Numerator, int Denominator);

/// <summary>
/// A bar/beat position. Bar and beat are 1-based; Ticks is the remainder inside the beat.
/// </summary>
public readonly record struct BarBeat(long Bar, int Beat, long Ticks)
{
    public override string ToString() => Ticks == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Bar}:{Beat}")
        : string.Create(CultureInfo.InvariantCulture, $"{Bar}:{Beat}+{Ticks}");
}

/// <summary>
/// Tempo and time signature changes of a song. Converts ticks to seconds and bar:beat positions.
/// Defaults to 120 BPM and 4/4 when the file has no such events.
/// </summary>
public sealed class TempoMap
{
    public TempoMap(int ticksPerQuarter, IEnumerable<TempoChange>? tempos = null, IEnumerable<TimeSignatureChange>? signatures = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerQuarter);

        TicksPerQuarter = ticksPerQuarter;
        Tempos = Normalise(tempos ?? [], t => t.Tick, new TempoChange(0, 500_000));
        TimeSignatures = Normalise(signatures ?? [], s => s.Tick, new TimeSignatureChange(0, 4, 4));
    }

    public int TicksPerQuarter { get; }

    public IReadOnlyList<TempoChange> Tempos { get; }

    public IReadOnlyList<TimeSignatureChange> TimeSignatures { get; }

    public static TempoMap FromItems(int ticksPerQuarter, IEnumerable<MidiItem> items)
    {
        var list = items.ToList();
        return new TempoMap(
            ticksPerQuarter,
            list.Where(i => i.Kind == ItemKind.Tempo).Select(i => new TempoChange(i.Tick, i.Value)),
            list.Where(i => i.Kind == ItemKind.TimeSignature).Select(i => new TimeSignatureChange(i.Tick, i.Numerator, i.Denominator)));
    }

    public double ToSeconds(long tick)
    {
        double seconds = 0;
        for (var i = 0; i < Tempos.Count; i++)
        {
            var start = Tempos[i].Tick;
            if (tick <= start)
            {
                break;
            }

            var end = i + 1 < Tempos.Count ? Math.Min(tick, Tempos[i + 1].Tick) : tick;
            seconds += (end - start) * (Tempos[i].MicrosecondsPerQuarter / 1_000_000.0) / TicksPerQuarter;
        }

        return seconds;
    }

    public long TicksPerBeat(long tick)
    {
        var sig = TimeSignatures.Last(s => s.Tick <= tick);
        return Math.Max(1, TicksPerQuarter * 4L / sig.Denominator);
    }

    /// <summary>
    /// Converts a tick to bar:beat. A time signature change that falls inside a bar starts a new bar.
    /// </summary>
    public BarBeat ToBarBeat(long tick)
    {
        long bar = 1;
        for (var i = 0; i < TimeSignatures.Count; i++)
        {
            var sig = TimeSignatures[i];
            var beatTicks = Math.Max(1, TicksPerQuarter * 4L / sig.Denominator);
            var barTicks = beatTicks * sig.Numerator;
            var next = i + 1 < TimeSignatures.Count ? TimeSignatures[i + 1].Tick : long.MaxValue;
            if (tick < next)
            {
                var delta = tick - sig.Tick;
                bar += delta / barTicks;
                var inBar = delta % barTicks;
                return new BarBeat(bar, (int)(inBar / beatTicks) + 1, inBar % beatTicks);
            }

            bar += (next - sig.Tick + barTicks - 1) / barTicks;
        }

        return new BarBeat(bar, 1, 0);
    }

    public string FormatPosition(long tick) => ToBarBeat(tick).ToString();

    /// <summary>
    /// Formats a tick length as beats, for example "1 beat", "0.5 beats" or "3 beats".
    /// </summary>
    public string FormatLength(long tick, long duration)
    {
        var beats = (double)duration / TicksPerBeat(tick);
        var text = beats.ToString("0.###", CultureInfo.InvariantCulture);
        return beats == 1 ? "1 beat" : text + " beats";
    }

    private static List<T> Normalise<T>(IEnumerable<T> items, Func<T, long> tick, T fallback)
    {
        var list = items.GroupBy(tick).Select(g => g.Last()).OrderBy(tick).ToList();
        if (list.Count == 0 || tick(list[0]) > 0)
        {
            list.Insert(0, fallback);
        }

        return list;
    }
}
