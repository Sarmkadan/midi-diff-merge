using System.Text;

namespace MidiDiffMerge;

/// <summary>
/// Conversion between SMF text meta payloads (such as track names) and strings.
/// </summary>
public static class MidiText
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Decodes a text payload as UTF-8 (a leading BOM is skipped), or as Latin-1 when the bytes are not valid UTF-8.
    /// Never throws; the result is empty for empty input.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> data)
    {
        var body = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? data[3..] : data;
        try
        {
            return StrictUtf8.GetString(body);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(data);
        }
    }

    /// <summary>
    /// Encodes text as UTF-8 without a byte order mark. Unpaired surrogates are replaced by U+FFFD.
    /// </summary>
    public static byte[] Encode(string text) => Utf8.GetBytes(text);
}
