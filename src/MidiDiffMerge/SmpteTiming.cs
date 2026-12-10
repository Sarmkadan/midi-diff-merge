using System.Globalization;

namespace MidiDiffMerge;

/// <summary>
/// Time base of an SMPTE division. Ticks are counted per frame, not per quarter note.
/// </summary>
/// <param name="NominalFrames">Frames per second used for timecode labels: 24, 25 or 30.</param>
/// <param name="DropFrame">True for 29.97 drop-frame (header value -29).</param>
/// <param name="TicksPerFrame">Ticks in one frame, from 1 to 255.</param>
public sealed record SmpteTiming(int NominalFrames, bool DropFrame, int TicksPerFrame)
{
    /// <summary>
    /// Real frame rate: 30000/1001 for drop-frame, otherwise <see cref="NominalFrames"/>.
    /// </summary>
    public double ExactFramesPerSecond => DropFrame ? 30000.0 / 1001.0 : NominalFrames;

    /// <summary>
    /// Decodes the division word. Returns null when bit 15 is clear (ticks per quarter note).
    /// </summary>
    /// <exception cref="MidiFormatException">The frame rate is not 24, 25, 29 or 30, or ticks per frame is zero.</exception>
    public static SmpteTiming? FromDivision(int division)
    {
        if ((division & 0x8000) == 0)
        {
            return null;
        }

        var high = (division >> 8) & 0xFF;
        var frameCode = high >= 0x80 ? high - 256 : high;
        var ticksPerFrame = division & 0xFF;
        if (ticksPerFrame == 0)
        {
            throw new MidiFormatException("SMPTE division must have ticks per frame above zero.");
        }

        return frameCode switch
        {
            -24 => new SmpteTiming(24, false, ticksPerFrame),
            -25 => new SmpteTiming(25, false, ticksPerFrame),
            -29 => new SmpteTiming(30, true, ticksPerFrame),
            -30 => new SmpteTiming(30, false, ticksPerFrame),
            _ => throw new MidiFormatException($"Unsupported SMPTE frame rate {-frameCode} in division 0x{division:X4}."),
        };
    }

    /// <summary>
    /// Real time in seconds for a tick offset from the start of the file.
    /// </summary>
    public double ToSeconds(long tick) => tick / (TicksPerFrame * ExactFramesPerSecond);

    /// <summary>
    /// Formats a tick as "hh:mm:ss:ff", with "+sub" appended when the tick is not on a frame boundary.
    /// Drop-frame labels skip frame numbers 0 and 1 of each minute except every tenth minute.
    /// </summary>
    public string FormatTimecode(long tick)
    {
        var frames = tick / TicksPerFrame;
        var sub = tick % TicksPerFrame;
        var label = frames;
        if (DropFrame)
        {
            var rem = frames % 17982;
            label += 18 * (frames / 17982) + (rem > 1 ? 2 * ((rem - 2) / 1798) : 0);
        }

        var n = NominalFrames;
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{label / (n * 3600L):00}:{label / (n * 60L) % 60:00}:{label / n % 60:00}:{label % n:00}");
        return sub == 0 ? text : string.Create(CultureInfo.InvariantCulture, $"{text}+{sub}");
    }
}
