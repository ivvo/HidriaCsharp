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
