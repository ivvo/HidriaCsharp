using System.Text;

namespace AuroraVisionGenerator.Core.Text;

/// <summary>
/// Besedilna datoteka, ki ohrani BOM in vrsto konca vrstice (Aurora piše .avcode brez BOM s CRLF, .avhmi z BOM in CRLF).
/// Vsebina je razdeljena v vrstice; zadnji element je lahko prazen niz, če se datoteka konča s koncem vrstice.
/// </summary>
public sealed class TextFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public bool HasBom { get; set; }
    public string NewLine { get; set; } = "\r\n";
    public List<string> Lines { get; set; } = new();

    public static TextFile Parse(byte[] bytes)
    {
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = Utf8NoBom.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
        var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
        return new TextFile { HasBom = hasBom, NewLine = newLine, Lines = text.Split(newLine).ToList() };
    }

    public static TextFile Load(string path) => Parse(File.ReadAllBytes(path));

    public string Text => string.Join(NewLine, Lines);

    public byte[] ToBytes()
    {
        var body = Utf8NoBom.GetBytes(Text);
        if (!HasBom) return body;
        var result = new byte[body.Length + 3];
        result[0] = 0xEF; result[1] = 0xBB; result[2] = 0xBF;
        Buffer.BlockCopy(body, 0, result, 3, body.Length);
        return result;
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, ToBytes());
    }
}
