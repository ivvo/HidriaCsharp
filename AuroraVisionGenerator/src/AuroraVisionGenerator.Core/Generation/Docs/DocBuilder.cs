using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AuroraVisionGenerator.Core.Generation.Docs;

/// <summary>
/// Preprost dokument (naslovi, odstavki, seznami, tabele, koda), ki se izpiše kot Markdown in kot samostojen HTML
/// (za tiskanje v PDF iz brskalnika). V besedilu sta dovoljena **krepko** in `koda`.
/// </summary>
public sealed class DocBuilder
{
    private abstract record Block;
    private sealed record Heading(int Level, string Text) : Block;
    private sealed record Para(string Text) : Block;
    private sealed record ListBlock(bool Numbered, IReadOnlyList<string> Items) : Block;
    private sealed record TableBlock(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows) : Block;
    private sealed record CodeBlock(string Text) : Block;
    private sealed record Note(string Text) : Block;

    private readonly List<Block> _blocks = new();

    public string Title { get; }
    public DocBuilder(string title) { Title = title; }

    public DocBuilder H(int level, string text) { _blocks.Add(new Heading(level, text)); return this; }
    public DocBuilder P(string text) { _blocks.Add(new Para(text)); return this; }
    public DocBuilder Bullets(params string[] items) { _blocks.Add(new ListBlock(false, items)); return this; }
    public DocBuilder Bullets(IEnumerable<string> items) => Bullets(items.ToArray());
    public DocBuilder Steps(params string[] items) { _blocks.Add(new ListBlock(true, items)); return this; }
    public DocBuilder Steps(IEnumerable<string> items) => Steps(items.ToArray());
    public DocBuilder Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows) { _blocks.Add(new TableBlock(headers, rows.ToList())); return this; }
    public DocBuilder Code(string text) { _blocks.Add(new CodeBlock(text)); return this; }
    public DocBuilder Warning(string text) { _blocks.Add(new Note(text)); return this; }

    // ---------------- Markdown ----------------
    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(Title).Append("\r\n\r\n");
        foreach (var b in _blocks)
        {
            switch (b)
            {
                case Heading h: sb.Append(new string('#', h.Level + 1)).Append(' ').Append(h.Text).Append("\r\n\r\n"); break;
                case Para p: sb.Append(p.Text).Append("\r\n\r\n"); break;
                case Note n: sb.Append("> **Pozor:** ").Append(n.Text).Append("\r\n\r\n"); break;
                case ListBlock l:
                    for (var i = 0; i < l.Items.Count; i++) sb.Append(l.Numbered ? $"{i + 1}. " : "- ").Append(l.Items[i]).Append("\r\n");
                    sb.Append("\r\n");
                    break;
                case TableBlock t:
                    sb.Append("| ").Append(string.Join(" | ", t.Headers.Select(MdCell))).Append(" |\r\n");
                    sb.Append('|').Append(string.Concat(t.Headers.Select(_ => "---|"))).Append("\r\n");
                    foreach (var r in t.Rows) sb.Append("| ").Append(string.Join(" | ", r.Select(MdCell))).Append(" |\r\n");
                    sb.Append("\r\n");
                    break;
                case CodeBlock c: sb.Append("```\r\n").Append(c.Text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n")).Append("\r\n```\r\n\r\n"); break;
            }
        }
        return sb.ToString();
    }

    private static string MdCell(string s) => s.Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");

    // ---------------- HTML ----------------
    public string ToHtml()
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html>\r\n<html lang=\"sl\">\r\n<head>\r\n<meta charset=\"utf-8\">\r\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\r\n");
        sb.Append("<title>").Append(WebUtility.HtmlEncode(Title)).Append("</title>\r\n<style>\r\n").Append(Css).Append("</style>\r\n</head>\r\n<body>\r\n<main>\r\n");
        sb.Append("<h1>").Append(Inline(Title)).Append("</h1>\r\n");
        foreach (var b in _blocks)
        {
            switch (b)
            {
                case Heading h: sb.Append($"<h{h.Level + 1}>").Append(Inline(h.Text)).Append($"</h{h.Level + 1}>\r\n"); break;
                case Para p: sb.Append("<p>").Append(Inline(p.Text)).Append("</p>\r\n"); break;
                case Note n: sb.Append("<p class=\"warn\"><b>Pozor:</b> ").Append(Inline(n.Text)).Append("</p>\r\n"); break;
                case ListBlock l:
                    var tag = l.Numbered ? "ol" : "ul";
                    sb.Append('<').Append(tag).Append(">\r\n");
                    foreach (var i in l.Items) sb.Append("<li>").Append(Inline(i)).Append("</li>\r\n");
                    sb.Append("</").Append(tag).Append(">\r\n");
                    break;
                case TableBlock t:
                    sb.Append("<div class=\"tw\"><table>\r\n<thead><tr>");
                    foreach (var h in t.Headers) sb.Append("<th>").Append(Inline(h)).Append("</th>");
                    sb.Append("</tr></thead>\r\n<tbody>\r\n");
                    foreach (var r in t.Rows)
                    {
                        sb.Append("<tr>");
                        foreach (var c in r) sb.Append("<td>").Append(Inline(c)).Append("</td>");
                        sb.Append("</tr>\r\n");
                    }
                    sb.Append("</tbody>\r\n</table></div>\r\n");
                    break;
                case CodeBlock c: sb.Append("<pre><code>").Append(WebUtility.HtmlEncode(c.Text)).Append("</code></pre>\r\n"); break;
            }
        }
        sb.Append("</main>\r\n</body>\r\n</html>\r\n");
        return sb.ToString();
    }

    private static string Inline(string s)
    {
        var e = WebUtility.HtmlEncode(s);
        e = Regex.Replace(e, @"`([^`]+)`", "<code>$1</code>");
        e = Regex.Replace(e, @"\*\*(.+?)\*\*", "<b>$1</b>");
        return e;
    }

    // ---------------- Word (.docx) ----------------
    // Isti videz kot orodjarna dokumentacije (D:\Claude\Dokumentacije\AuroraVision\_src\gen_docs.ps1): Calibri,
    // naslovi #1F497D, alineje "•", koda Consolas na #F2F2F2; OOXML zip brez zunanjih knjižnic (Word COM na tem PC visi).
    public byte[] ToDocx()
    {
        var b = new StringBuilder();
        b.Append(DocxPara(Title, "center", 0, 60, 0, null, 44, true, false, "1F497D", outline: null));
        foreach (var blk in _blocks)
        {
            switch (blk)
            {
                case Heading h:
                    var (sz, color, before) = h.Level switch { 1 => (30, "1F497D", 280), 2 => (24, "373737", 180), _ => (22, "373737", 140) };
                    b.Append(DocxPara(h.Text, "left", before, 80, 0, null, sz, true, false, color, outline: h.Level - 1, keepNext: true));
                    break;
                case Para p: b.Append(DocxPara(p.Text, "both", 0, 120, 0, null, 21, false, false, null)); break;
                case Note n: b.Append(DocxPara("**Pozor:** " + n.Text, "left", 60, 160, 0, "FFF4E0", 21, false, false, null, leftBorder: "E3A33A")); break;
                case ListBlock l:
                    for (var i = 0; i < l.Items.Count; i++)
                        b.Append(DocxPara((l.Numbered ? $"{i + 1}.  " : "\u2022  ") + l.Items[i], "left", 0, 60, 360, null, 21, false, false, null, hanging: 280));
                    b.Append(DocxPara("", "left", 0, 60, 0, null, 10, false, false, null));
                    break;
                case TableBlock t: b.Append(DocxTable(t)); break;
                case CodeBlock c:
                    foreach (var line in c.Text.Replace("\r", "").Split('\n'))
                        b.Append(DocxRawPara(line, 240, "F2F2F2", "Consolas", 17));
                    b.Append(DocxPara("", "left", 0, 60, 0, null, 10, false, false, null));
                    break;
            }
        }
        var doc = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body>"
            + b + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1000\" w:right=\"1080\" w:bottom=\"1000\" w:left=\"1080\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";
        const string ct = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>";
        const string rels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>";
        const string docRels = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"></Relationships>";
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            Add("[Content_Types].xml", ct);
            Add("_rels/.rels", rels);
            Add("word/document.xml", doc);
            Add("word/_rels/document.xml.rels", docRels);
        }
        return ms.ToArray();
    }

    private static string X(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string RPr(string font, int sz, bool bold, bool italic, string? color, string? shade = null)
    {
        var x = $"<w:rPr><w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:cs=\"{font}\"/>";
        if (bold) x += "<w:b/>";
        if (italic) x += "<w:i/>";
        if (color != null) x += $"<w:color w:val=\"{color}\"/>";
        if (shade != null) x += $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{shade}\"/>";
        return x + $"<w:sz w:val=\"{sz}\"/><w:szCs w:val=\"{sz}\"/></w:rPr>";
    }

    /// <summary>Teki odstavka z **krepko** in `koda`.</summary>
    private static string Runs(string text, int sz, bool bold, bool italic, string? color)
    {
        var sb = new StringBuilder();
        foreach (var part in Regex.Split(text, @"(\*\*.+?\*\*|`[^`]+`)"))
        {
            if (part.Length == 0) continue;
            string rpr, t;
            if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4) { rpr = RPr("Calibri", sz, true, italic, color); t = part[2..^2]; }
            else if (part.StartsWith("`") && part.EndsWith("`") && part.Length > 2) { rpr = RPr("Consolas", Math.Max(sz - 2, 14), bold, italic, color, "F2F2F2"); t = part[1..^1]; }
            else { rpr = RPr("Calibri", sz, bold, italic, color); t = part; }
            sb.Append("<w:r>").Append(rpr).Append("<w:t xml:space=\"preserve\">").Append(X(t)).Append("</w:t></w:r>");
        }
        return sb.ToString();
    }

    private static string DocxPara(string text, string jc, int before, int after, int left, string? shade, int sz, bool bold, bool italic, string? color,
        int? outline = null, bool keepNext = false, int hanging = 0, string? leftBorder = null)
    {
        var p = "<w:p><w:pPr>";
        if (keepNext) p += "<w:keepNext/>";
        if (leftBorder != null) p += $"<w:pBdr><w:left w:val=\"single\" w:sz=\"24\" w:space=\"6\" w:color=\"{leftBorder}\"/></w:pBdr>";
        if (shade != null) p += $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{shade}\"/>";
        p += $"<w:spacing w:before=\"{before}\" w:after=\"{after}\" w:line=\"276\" w:lineRule=\"auto\"/>";
        if (left > 0 || hanging > 0) p += $"<w:ind w:left=\"{left}\"" + (hanging > 0 ? $" w:hanging=\"{hanging}\"" : "") + "/>";
        p += $"<w:jc w:val=\"{jc}\"/>";
        if (outline != null) p += $"<w:outlineLvl w:val=\"{outline}\"/>";
        return p + "</w:pPr>" + Runs(text, sz, bold, italic, color) + "</w:p>";
    }

    private static string DocxRawPara(string text, int left, string shade, string font, int sz) =>
        $"<w:p><w:pPr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{shade}\"/><w:spacing w:before=\"0\" w:after=\"0\"/><w:ind w:left=\"{left}\"/></w:pPr>"
        + $"<w:r>{RPr(font, sz, false, false, null)}<w:t xml:space=\"preserve\">{X(text)}</w:t></w:r></w:p>";

    private static string DocxTable(TableBlock t)
    {
        const string border = "C6D3E3";
        var sb = new StringBuilder("<w:tbl><w:tblPr><w:tblW w:w=\"5000\" w:type=\"pct\"/><w:tblBorders>");
        foreach (var side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
            sb.Append($"<w:{side} w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"{border}\"/>");
        sb.Append("</w:tblBorders><w:tblLayout w:type=\"autofit\"/><w:tblCellMar><w:left w:w=\"80\" w:type=\"dxa\"/><w:right w:w=\"80\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>");
        var colW = 9746 / Math.Max(1, t.Headers.Count); // širina besedila A4 z robovi 1080
        foreach (var _ in t.Headers) sb.Append($"<w:gridCol w:w=\"{colW}\"/>");
        sb.Append("</w:tblGrid>");
        void Row(IEnumerable<string> cells, bool head)
        {
            sb.Append("<w:tr>");
            if (head) sb.Append("<w:trPr><w:tblHeader/><w:cantSplit/></w:trPr>");
            else sb.Append("<w:trPr><w:cantSplit/></w:trPr>");
            foreach (var c in cells)
            {
                sb.Append("<w:tc><w:tcPr>");
                if (head) sb.Append("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"DCE6F1\"/>");
                sb.Append("</w:tcPr><w:p><w:pPr><w:spacing w:before=\"20\" w:after=\"20\"/></w:pPr>").Append(Runs(c, 18, head, false, head ? "1F497D" : null)).Append("</w:p></w:tc>");
            }
            sb.Append("</w:tr>");
        }
        Row(t.Headers, true);
        foreach (var r in t.Rows) Row(r, false);
        sb.Append("</w:tbl>");
        sb.Append(DocxPara("", "left", 0, 80, 0, null, 10, false, false, null));
        return sb.ToString();
    }

    private const string Css = """
:root { --fg: #1d2330; --muted: #5b6475; --line: #d5dae3; --head: #0b3d91; --bg: #ffffff; --code: #f2f4f8; --warn: #fff4e0; --warnline: #e3a33a; }
@media (prefers-color-scheme: dark) { :root { --fg: #e6e9ef; --muted: #a3abba; --line: #3a4150; --head: #8fb4ff; --bg: #161a22; --code: #222835; --warn: #3a2f1a; --warnline: #c48a2c; } }
body { margin: 0; background: var(--bg); color: var(--fg); font: 15px/1.5 "Segoe UI", Arial, sans-serif; }
main { max-width: 1050px; margin: 0 auto; padding: 24px 16px 48px; }
h1 { color: var(--head); font-size: 26px; margin: 0 0 12px; }
h2 { color: var(--head); font-size: 20px; margin: 28px 0 8px; border-bottom: 2px solid var(--line); padding-bottom: 4px; }
h3 { font-size: 16px; margin: 20px 0 6px; }
h4 { font-size: 15px; margin: 16px 0 4px; color: var(--muted); }
code { background: var(--code); padding: 1px 4px; border-radius: 3px; font-family: Consolas, monospace; font-size: 13px; }
pre { background: var(--code); padding: 10px 12px; border-radius: 4px; overflow-x: auto; }
pre code { padding: 0; }
.tw { overflow-x: auto; margin: 8px 0 14px; }
table { border-collapse: collapse; font-size: 13.5px; min-width: 50%; }
th, td { border: 1px solid var(--line); padding: 4px 8px; text-align: left; vertical-align: top; }
th { background: var(--code); }
.warn { background: var(--warn); border-left: 4px solid var(--warnline); padding: 8px 12px; }
@media print { body { font-size: 11pt; } main { max-width: none; padding: 0; } h2 { break-after: avoid; } table, pre { break-inside: avoid; } }

""";
}
