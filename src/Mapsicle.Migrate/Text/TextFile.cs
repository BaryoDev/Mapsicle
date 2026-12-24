using System.Text;

namespace Mapsicle.Migrate.Text;

/// <summary>
/// A file read so that writing it back unchanged gives the same bytes, whatever its encoding.
/// </summary>
internal sealed class TextFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly byte[] _original;
    private readonly Encoding _encoding;
    private readonly byte[] _preamble;

    private TextFile(string path, byte[] original, Encoding encoding, byte[] preamble, string text)
    {
        Path = path;
        _original = original;
        _encoding = encoding;
        _preamble = preamble;
        OriginalText = text;
        Text = text;
    }

    public string Path { get; }
    public string OriginalText { get; }
    public string Text { get; private set; }
    public bool Changed => !string.Equals(Text, OriginalText, StringComparison.Ordinal);

    /// <summary>The line ending most used in the file, for any line that has to be added.</summary>
    public string NewLine
    {
        get
        {
            var crlf = 0;
            var lf = 0;
            for (var i = 0; i < OriginalText.Length; i++)
            {
                if (OriginalText[i] != '\n')
                    continue;
                if (i > 0 && OriginalText[i - 1] == '\r')
                    crlf++;
                else
                    lf++;
            }
            return crlf > lf ? "\r\n" : "\n";
        }
    }

    public static TextFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var (encoding, preamble) = Detect(bytes);
        var text = encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length);
        return new TextFile(path, bytes, encoding, preamble, text);
    }

    public void Replace(string text) => Text = text;

    public void Save()
    {
        if (!Changed)
            return;
        using var stream = new FileStream(Path, FileMode.Create, FileAccess.Write);
        stream.Write(_preamble);
        stream.Write(_encoding.GetBytes(Text));
    }

    public void Restore() => File.WriteAllBytes(Path, _original);

    private static (Encoding, byte[]) Detect(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
            return (StrictOrLatin(bytes, 3), [0xEF, 0xBB, 0xBF]);
        if (bytes is [0xFF, 0xFE, ..])
            return (new UnicodeEncoding(bigEndian: false, byteOrderMark: false), [0xFF, 0xFE]);
        if (bytes is [0xFE, 0xFF, ..])
            return (new UnicodeEncoding(bigEndian: true, byteOrderMark: false), [0xFE, 0xFF]);
        return (StrictOrLatin(bytes, 0), []);
    }

    /// <summary>
    /// A file that is not valid UTF-8 is read as Latin-1, which maps every byte to one character and
    /// back. The characters may be the wrong ones for display, but the bytes survive.
    /// </summary>
    private static Encoding StrictOrLatin(byte[] bytes, int skip)
    {
        try
        {
            StrictUtf8.GetCharCount(bytes, skip, bytes.Length - skip);
            return StrictUtf8;
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1;
        }
    }
}
