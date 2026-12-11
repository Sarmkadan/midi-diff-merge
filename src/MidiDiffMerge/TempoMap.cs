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
        List<TempoChange> tempoList = tempos?.ToList() ?? [];
        List<TimeSignatureChange> signatureList = signatures?.ToList() ?? [];
        var validTempos = tempoList.Where(t => t.MicrosecondsPerQuarter >= 1).ToList();
        var validSignatures = signatureList.Where(s => s.Numerator >= 1 && s.Denominator >= 1).ToList();
        IgnoredEventCount = (tempoList.Count - validTempos.Count) + (signatureList.Count - validSignatures.Count);
        Tempos = Normalise(validTempos, t => t.Tick, new TempoChange(0, 500_000));
        TimeSignatures = Normalise(validSignatures, s => s.Tick, new TimeSignatureChange(0, 4, 4));
    }

    /// <summary>
    /// Absolute-time mode for SMPTE files: positions are timecodes and tempo/time-signature events are ignored.
    /// </summary>
    public TempoMap(SmpteTiming smpte)
    {
        ArgumentNullException.ThrowIfNull(smpte);

        Smpte = smpte;
        TicksPerQuarter = 0;
        Tempos = [];
        TimeSignatures = [];
    }

    /// <summary>
    /// Ticks per quarter note; 0 in absolute-time mode.
    /// </summary>
    public int TicksPerQuarter { get; }

    /// <summary>
    /// Frame timing in absolute-time mode; null when positions are bar:beat.
    /// </summary>
    public SmpteTiming? Smpte { get; }

    public IReadOnlyList<TempoChange> Tempos { get; }

    public IReadOnlyList<TimeSignatureChange> TimeSignatures { get; }

    /// <summary>
    /// Number of tempo and time-signature entries the constructor dropped for non-positive values
    /// (tempo below 1 µs/quarter, numerator or denominator below 1). Includes file time signatures whose denominator
    /// power is above 7. Zero in absolute-time mode.
    /// </summary>
    public int IgnoredEventCount { get; }

    public static TempoMap FromItems(int ticksPerQuarter, IEnumerable<MidiItem> items)
    {
        var list = items.ToList();
        return new TempoMap(
            ticksPerQuarter,
            list.Where(i => i.Kind == ItemKind.Tempo).Select(i => new TempoChange(i.Tick, i.Value)),
            list.Where(i => i.Kind == ItemKind.TimeSignature).Select(i => new TimeSignatureChange(i.Tick, i.Numerator, DenominatorOf(i))));
    }

    // Powers above 7 (denominator above 128) are not sane and overflow int. Mapping them to 0 lets the constructor drop and count them.
    private static int DenominatorOf(MidiItem item)
    {
        var power = (item.Value >> 16) & 0xFF;
        return power > 7 ? 0 : item.Denominator;
    }

    public double ToSeconds(long tick)
    {
        if (Smpte is not null)
        {
            return Smpte.ToSeconds(tick);
        }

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
        ThrowIfAbsolute();
        var sig = TimeSignatures.Last(s => s.Tick <= tick);
        return Math.Max(1, TicksPerQuarter * 4L / sig.Denominator);
    }

    /// <summary>
    /// Converts a tick to bar:beat. A time signature change that falls inside a bar starts a new bar.
    /// </summary>
    public BarBeat ToBarBeat(long tick)
    {
        ThrowIfAbsolute();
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

    /// <summary>
    /// True when the time signature at <paramref name="index"/> starts on a barline of the meter in force before it.
    /// Entry 0 and every entry in absolute-time mode count as aligned. A false result means <see cref="ToBarBeat"/>
    /// counts the partial bar before the change as a full bar.
    /// </summary>
    public bool StartsOnBarline(int index)
    {
        if (Smpte is not null || index <= 0)
        {
            return true;
        }

        var before = TimeSignatures[index - 1];
        var barTicks = Math.Max(1, TicksPerQuarter * 4L / before.Denominator) * before.Numerator;
        return (TimeSignatures[index].Tick - before.Tick) % barTicks == 0;
    }

    /// <summary>
    /// Formats a tick as bar:beat, or as "hh:mm:ss:ff" timecode in absolute-time mode.
    /// </summary>
    public string FormatPosition(long tick) => Smpte is null ? ToBarBeat(tick).ToString() : Smpte.FormatTimecode(tick);

    /// <summary>
    /// Formats a tick length as beats, for example "1 beat", "0.5 beats" or "3 beats".
    /// In absolute-time mode it is formatted as seconds, for example "0.04 s".
    /// </summary>
    public string FormatLength(long tick, long duration)
    {
        if (Smpte is not null)
        {
            return ToSeconds(duration).ToString("0.###", CultureInfo.InvariantCulture) + " s";
        }

        var beats = (double)duration / TicksPerBeat(tick);
        var text = beats.ToString("0.###", CultureInfo.InvariantCulture);
        return beats == 1 ? "1 beat" : text + " beats";
    }

    private void ThrowIfAbsolute()
    {
        if (Smpte is not null)
        {
            throw new InvalidOperationException("Bar:beat positions need quarter-note timing; this map uses SMPTE timing.");
        }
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
