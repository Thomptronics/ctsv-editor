using System.Text;

namespace CtsvEditor.Core;

/// <summary>The encoding a file was read with, and whether it started with a byte-order mark.</summary>
public sealed record TextEncoding(Encoding Encoding, bool HasBom, int BomLength)
{
    public string DisplayName => EncodingChoices.NameOf(Encoding) + (HasBom ? " with BOM" : "");
}

/// <summary>Encodings the user can pick from when reopening a file.</summary>
public static class EncodingChoices
{
    // Must come first: static initializers run in order, and Windows-1252 needs the code-pages provider.
    private static readonly bool s_registered = RegisterCodePages();

    private static bool RegisterCodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return true;
    }

    public static Encoding Utf8 { get; } = new UTF8Encoding(false);
    public static Encoding Utf16LE { get; } = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
    public static Encoding Utf16BE { get; } = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
    public static Encoding Utf32LE { get; } = new UTF32Encoding(bigEndian: false, byteOrderMark: false);
    public static Encoding Utf32BE { get; } = new UTF32Encoding(bigEndian: true, byteOrderMark: false);
    public static Encoding Windows1252 { get; } = Encoding.GetEncoding(1252);

    /// <summary>The choices shown in the "Reopen with Encoding" menu.</summary>
    public static IReadOnlyList<Encoding> Menu { get; } = [Utf8, Utf16LE, Utf16BE, Windows1252];

    public static string NameOf(Encoding e) => e.CodePage switch
    {
        65001 => "UTF-8",
        1200 => "UTF-16 LE",
        1201 => "UTF-16 BE",
        12000 => "UTF-32 LE",
        12001 => "UTF-32 BE",
        1252 => "Windows-1252",
        _ => e.WebName,
    };
}

public static class TextEncodingDetector
{
    /// <summary>
    /// Detects the encoding from a byte-order mark. Without one, uses UTF-8 if the bytes are
    /// valid UTF-8, otherwise Windows-1252 (the usual encoding for files saved by older Windows apps).
    /// </summary>
    public static TextEncoding Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return new(EncodingChoices.Utf8, true, 3);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00])) return new(EncodingChoices.Utf32LE, true, 4);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF])) return new(EncodingChoices.Utf32BE, true, 4);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return new(EncodingChoices.Utf16LE, true, 2);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return new(EncodingChoices.Utf16BE, true, 2);

        return IsValidUtf8(bytes)
            ? new(EncodingChoices.Utf8, false, 0)
            : new(EncodingChoices.Windows1252, false, 0);
    }

    /// <summary>Uses the encoding the user chose, skipping that encoding's BOM if the file has one.</summary>
    public static TextEncoding ForChoice(ReadOnlySpan<byte> bytes, Encoding chosen)
    {
        ReadOnlySpan<byte> bom = chosen.CodePage switch
        {
            65001 => [0xEF, 0xBB, 0xBF],
            1200 => [0xFF, 0xFE],
            1201 => [0xFE, 0xFF],
            12000 => [0xFF, 0xFE, 0x00, 0x00],
            12001 => [0x00, 0x00, 0xFE, 0xFF],
            _ => [],
        };
        bool hasBom = bom.Length > 0 && bytes.StartsWith(bom);
        return new(chosen, hasBom, hasBom ? bom.Length : 0);
    }

    private static bool IsValidUtf8(ReadOnlySpan<byte> bytes) => System.Text.Unicode.Utf8.IsValid(bytes);
}
