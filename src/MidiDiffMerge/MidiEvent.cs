namespace MidiDiffMerge;

/// <summary>
/// Category of a raw SMF event.
/// </summary>
public enum MidiEventKind
{
    Channel,
    Meta,
    Sysex,
}

/// <summary>
/// A raw event from an SMF track with an absolute tick position.
/// For channel events <see cref="Data"/> holds the 1-2 data bytes, for meta events the payload,
/// and for sysex events the bytes following the length (status is 0xF0 or 0xF7).
/// </summary>
public sealed record MidiEvent(long Tick, MidiEventKind Kind, byte Status, byte MetaType, byte[] Data)
{
    public const byte MetaTrackName = 0x03;
    public const byte MetaEndOfTrack = 0x2F;
    public const byte MetaTempo = 0x51;
    public const byte MetaTimeSignature = 0x58;

    public int Channel => Kind == MidiEventKind.Channel ? Status & 0x0F : -1;

    public int Command => Kind == MidiEventKind.Channel ? Status & 0xF0 : Status;

    public bool IsNoteOn => Command == 0x90 && Data.Length > 1 && Data[1] > 0;

    public bool IsNoteOff => Command == 0x80 || (Command == 0x90 && Data.Length > 1 && Data[1] == 0);

    public bool IsMeta(byte type) => Kind == MidiEventKind.Meta && MetaType == type;

    public bool ContentEquals(MidiEvent other) =>
        Tick == other.Tick && Kind == other.Kind && Status == other.Status && MetaType == other.MetaType &&
        Data.AsSpan().SequenceEqual(other.Data);

    public static int DataLength(int status) => (status & 0xF0) switch
    {
        0xC0 or 0xD0 => 1,
        _ => 2,
    };

    public static MidiEvent ChannelEvent(long tick, int command, int channel, int data1, int data2 = 0)
    {
        var status = (byte)((command & 0xF0) | (channel & 0x0F));
        var data = DataLength(status) == 1 ? new[] { (byte)data1 } : new[] { (byte)data1, (byte)data2 };
        return new MidiEvent(tick, MidiEventKind.Channel, status, 0, data);
    }

    public static MidiEvent NoteOn(long tick, int channel, int pitch, int velocity) => ChannelEvent(tick, 0x90, channel, pitch, velocity);

    public static MidiEvent NoteOff(long tick, int channel, int pitch, int velocity = 64) => ChannelEvent(tick, 0x80, channel, pitch, velocity);

    public static MidiEvent ControlChange(long tick, int channel, int controller, int value) => ChannelEvent(tick, 0xB0, channel, controller, value);

    public static MidiEvent ProgramChange(long tick, int channel, int program) => ChannelEvent(tick, 0xC0, channel, program);

    public static MidiEvent Meta(long tick, byte type, byte[] data) => new(tick, MidiEventKind.Meta, 0xFF, type, data);

    public static MidiEvent TrackName(long tick, string name) => Meta(tick, MetaTrackName, System.Text.Encoding.Latin1.GetBytes(name));

    public static MidiEvent EndOfTrack(long tick) => Meta(tick, MetaEndOfTrack, []);

    public static MidiEvent Tempo(long tick, int microsecondsPerQuarter) =>
        Meta(tick, MetaTempo, [(byte)(microsecondsPerQuarter >> 16), (byte)(microsecondsPerQuarter >> 8), (byte)microsecondsPerQuarter]);

    public static MidiEvent TimeSignature(long tick, int numerator, int denominatorPower, int clocksPerClick = 24, int thirtySecondsPerQuarter = 8) =>
        Meta(tick, MetaTimeSignature, [(byte)numerator, (byte)denominatorPower, (byte)clocksPerClick, (byte)thirtySecondsPerQuarter]);

    public static MidiEvent Sysex(long tick, byte[] data, bool continuation = false) =>
        new(tick, MidiEventKind.Sysex, continuation ? (byte)0xF7 : (byte)0xF0, 0, data);
}
