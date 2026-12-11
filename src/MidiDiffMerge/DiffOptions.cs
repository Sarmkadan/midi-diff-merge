namespace MidiDiffMerge;

/// <summary>
/// Tolerances that decide when two items are the same item and when a matched item counts as changed.
/// All tick values are in file ticks.
/// </summary>
public sealed record DiffOptions
{
    public static DiffOptions Exact { get; } = new();

    /// <summary>
    /// Grid size in ticks; onsets and durations are snapped to it before comparison. 0 disables snapping.
    /// </summary>
    public long Quantize { get; init; }

    /// <summary>
    /// Maximum onset distance (after snapping) for two items to be considered the same item.
    /// </summary>
    public long OnsetTolerance { get; init; }

    /// <summary>
    /// Maximum onset distance (after snapping) between a removed and an inserted item of the same kind, channel and
    /// key that are reported as one moved item (a change) instead of a removal plus an insertion. 0 disables move detection.
    /// </summary>
    public long MoveWindow { get; init; }

    /// <summary>
    /// Maximum duration difference (after snapping) that is not reported as a change.
    /// </summary>
    public long DurationTolerance { get; init; }

    /// <summary>
    /// Maximum velocity difference that is not reported as a change.
    /// </summary>
    public int VelocityTolerance { get; init; }

    /// <summary>
    /// When true, a note whose release velocity differs (<see cref="MidiItem.OffVelocity"/>) is reported as changed.
    /// </summary>
    public bool CompareOffVelocity { get; init; }

    public long Snap(long ticks)
    {
        if (Quantize <= 0)
        {
            return ticks;
        }

        return (long)Math.Round((double)ticks / Quantize, MidpointRounding.AwayFromZero) * Quantize;
    }

    /// <summary>
    /// True when both items describe the same event slot: kind, channel and onset within tolerance, plus key.
    /// For program changes the key is the program number, which is the value, so it is not part of the slot.
    /// </summary>
    public bool SameIdentity(MidiItem a, MidiItem b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var sameKey = a.Kind == ItemKind.ProgramChange || a.Key == b.Key;
        return a.Kind == b.Kind && a.Channel == b.Channel && sameKey &&
               Math.Abs(Snap(a.Tick) - Snap(b.Tick)) <= OnsetTolerance;
    }

    /// <summary>
    /// True when the items are the same slot and no value differs beyond tolerance.
    /// </summary>
    public bool Equivalent(MidiItem a, MidiItem b)
    {
        if (!SameIdentity(a, b))
        {
            return false;
        }

        if (a.Kind == ItemKind.Note)
        {
            return Math.Abs(Snap(a.Duration) - Snap(b.Duration)) <= DurationTolerance &&
                   Math.Abs(a.Value - b.Value) <= VelocityTolerance &&
                   (!CompareOffVelocity || a.OffVelocity == b.OffVelocity);
        }

        if (a.Kind == ItemKind.ProgramChange)
        {
            return a.Key == b.Key;
        }

        return a.Value == b.Value;
    }
}
