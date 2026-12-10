namespace MidiDiffMerge.Tests;

internal static class SongBuilder
{
    public const int Ppq = 480;

    public static MidiItem N(long tick, int pitch, long duration = Ppq, int velocity = 100, int channel = 0) =>
        new(ItemKind.Note, tick, channel, pitch, velocity, duration);

    public static MidiItem Cc(long tick, int controller, int value, int channel = 0) =>
        new(ItemKind.ControlChange, tick, channel, controller, value);

    public static TrackModel Track(string? name, params MidiItem[] items)
    {
        var others = name is null ? Array.Empty<MidiEvent>() : [MidiEvent.TrackName(0, name)];
        return new TrackModel(name, items, others, items.Length == 0 ? 0 : items.Max(i => i.EndTick));
    }

    public static SongModel Song(params TrackModel[] tracks) =>
        new(1, Ppq, [MidiItem.Tempo(0, 500_000), MidiItem.TimeSignature(0, 4, 2)], tracks);

    public static SongModel Song(IEnumerable<MidiItem> conductor, params TrackModel[] tracks) =>
        new(1, Ppq, conductor, tracks);

    public static SongModel RoundTrip(SongModel song) => SongModel.FromFile(SmfReader.Read(SmfWriter.ToBytes(song.ToFile())));
}
