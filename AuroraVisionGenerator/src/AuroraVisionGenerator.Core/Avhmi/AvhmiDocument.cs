using System.Text.RegularExpressions;
using System.Xml;
using AuroraVisionGenerator.Core.Text;

namespace AuroraVisionGenerator.Core.Avhmi;

/// <summary>
/// .avhmi (HMI) kot vrstice. Urejanje je vrstično (kot jih zapiše Aurora: 2 presledka zamika na nivo),
/// da ostanejo ogromne base64 vrstice slik in vrstni red elementov nedotaknjeni.
/// Kontrolo poiščemo po &lt;Name&gt; (lastnost je za 2 presledka globlje od značke kontrole).
/// </summary>
public sealed class AvhmiDocument
{
    private static readonly Regex NameRx = new(@"^(?<indent> +)<Name>(?<name>[^<]*)</Name>$", RegexOptions.Compiled);
    private static readonly Regex BindingRx = new(@"<(?<kind>Input|Output|Event)\s+(?<attrs>[^>]*?)/>", RegexOptions.Compiled);
    private static readonly Regex AttrRx = new(@"(\w+)=""([^""]*)""", RegexOptions.Compiled);

    public TextFile File { get; }
    public List<string> Lines => File.Lines;

    private AvhmiDocument(TextFile file) { File = file; }

    public static AvhmiDocument Load(string path) => new(TextFile.Load(path));
    public static AvhmiDocument Parse(TextFile file) => new(file);

    public void Save(string path) => File.Save(path);

    /// <summary>Vse kontrole z imenom (vrstica &lt;Name&gt; na nivoju lastnosti kontrole). Stolpci tabel (Item/Name) niso kontrole.</summary>
    public IEnumerable<AvhmiControl> Controls
    {
        get
        {
            for (var i = 0; i < Lines.Count; i++)
            {
                var m = NameRx.Match(Lines[i]);
                if (!m.Success) continue;
                var c = TryGetControl(i, m.Groups["indent"].Value);
                if (c != null) yield return c;
            }
        }
    }

    public AvhmiControl? FindControl(string name)
    {
        var hits = Controls.Where(c => c.Name == name).ToList();
        if (hits.Count > 1) throw new InvalidOperationException($"Kontrola {name} v .avhmi ni enolična ({hits.Count}x).");
        return hits.FirstOrDefault();
    }

    public AvhmiControl GetControl(string name) => FindControl(name) ?? throw new KeyNotFoundException($"Kontrola {name} ne obstaja v .avhmi.");

    private AvhmiControl? TryGetControl(int nameLine, string propIndent)
    {
        if (propIndent.Length < 2) return null;
        var ctrlIndent = propIndent[..^2];
        var start = nameLine - 1;
        while (start >= 0)
        {
            var l = Lines[start];
            var lead = l.Length - l.TrimStart(' ').Length;
            if (l.Length > 0 && lead < ctrlIndent.Length) return null; // prišli smo do starša – ni kontrola
            if (lead == ctrlIndent.Length && l.Length > lead + 1 && l[lead] == '<')
            {
                if (l[lead + 1] == '/') { start--; continue; }
                if (!IsOpenTag(l, ctrlIndent)) return null; // npr. <Item type="…"> – stolpec tabele, ne kontrola
                break;
            }
            start--;
        }
        if (start < 0) return null;
        var tag = Lines[start].Trim()[1..^1];
        if (tag == "Item") return null;
        var end = nameLine;
        var close = ctrlIndent + "</" + tag + ">";
        while (end < Lines.Count && Lines[end] != close) end++;
        if (end >= Lines.Count) return null;
        var name = NameRx.Match(Lines[nameLine]).Groups["name"].Value;
        return new AvhmiControl(this, tag, name, start, end, propIndent);
    }

    private static bool IsOpenTag(string line, string indent) =>
        line.Length > indent.Length + 2 && line.StartsWith(indent) && line[indent.Length] == '<' && line[indent.Length + 1] != '/'
        && line.EndsWith(">") && line.IndexOf(' ', indent.Length) < 0 && !line.Contains("</");

    /// <summary>Vse vezave v datoteki (Input/Output/Event) z atributi.</summary>
    public IEnumerable<AvhmiBinding> Bindings
    {
        get
        {
            for (var i = 0; i < Lines.Count; i++)
            {
                foreach (Match m in BindingRx.Matches(Lines[i]))
                {
                    var attrs = AttrRx.Matches(m.Groups["attrs"].Value).ToDictionary(a => a.Groups[1].Value, a => a.Groups[2].Value);
                    yield return new AvhmiBinding(m.Groups["kind"].Value, attrs, i);
                }
            }
        }
    }

    /// <summary>Preveri, da je datoteka veljaven XML (Aurora jo bere kot XML).</summary>
    public void EnsureWellFormedXml()
    {
        var x = new XmlDocument();
        x.LoadXml(File.Text);
    }
}

public sealed record AvhmiBinding(string Kind, IReadOnlyDictionary<string, string> Attributes, int Line)
{
    public string? Get(string key) => Attributes.TryGetValue(key, out var v) ? v : null;
}

/// <summary>Kontrola v .avhmi – obseg vrstic [Start, End] in zamik lastnosti.</summary>
public sealed class AvhmiControl
{
    // Vrstni red lastnosti, kot jih serializira Aurora (abecedno, Controls in Binding na koncu).
    private static readonly string[] PropertyOrder =
    {
        "Anchor", "AutoScroll", "AutoSize", "BackColor", "BackgroundImage", "BackgroundImageLayout", "BorderStyle", "Columns", "DecimalPlaces",
        "Dock", "DropDownStyle", "FlatAppearance", "FlatStyle", "Font", "ForeColor", "FormattingEnabled", "GridLines", "HeaderVisible",
        "InitialPageName", "Items", "Location", "LogChanges", "Maximum", "Minimum", "Name", "Padding", "Selection", "Size",
        "TabIndex", "TabStop", "Text", "TextAlign", "UseVisualStyleBackColor", "Value", "Controls", "Binding", "DesignerAttributes"
    };

    private readonly AvhmiDocument _doc;

    internal AvhmiControl(AvhmiDocument doc, string tag, string name, int start, int end, string propIndent)
    {
        _doc = doc; Tag = tag; Name = name; Start = start; End = end; PropIndent = propIndent;
    }

    public string Tag { get; }
    public string Name { get; }
    public int Start { get; }
    public int End { get; }
    public string PropIndent { get; }
    public string ControlIndent => PropIndent[..^2];

    public IEnumerable<string> BlockLines => _doc.Lines.GetRange(Start, End - Start + 1);

    /// <summary>Indeks vrstice neposredne enovrstične lastnosti (npr. &lt;Size&gt;…&lt;/Size&gt;) ali -1.</summary>
    public int FindPropertyLine(string property)
    {
        var prefix = PropIndent + "<" + property + ">";
        for (var i = Start + 1; i < End; i++)
            if (_doc.Lines[i].StartsWith(prefix) && _doc.Lines[i].EndsWith("</" + property + ">")) return i;
        return -1;
    }

    public string? GetProperty(string property)
    {
        var i = FindPropertyLine(property);
        if (i < 0) return null;
        var l = _doc.Lines[i].Trim();
        return l.Substring(property.Length + 2, l.Length - 2 * property.Length - 5);
    }

    /// <summary>Nastavi ali vstavi enovrstično lastnost na mesto po Aurorinem vrstnem redu.</summary>
    public void SetProperty(string property, string value)
    {
        var line = $"{PropIndent}<{property}>{value}</{property}>";
        var i = FindPropertyLine(property);
        if (i >= 0) { _doc.Lines[i] = line; return; }
        var rank = Array.IndexOf(PropertyOrder, property);
        if (rank < 0) rank = PropertyOrder.Length;
        var at = End;
        for (var j = Start + 1; j < End; j++)
        {
            var l = _doc.Lines[j];
            if (!l.StartsWith(PropIndent + "<") || l.StartsWith(PropIndent + "</") || l.StartsWith(PropIndent + " ")) continue;
            var tag = l[(PropIndent.Length + 1)..].Split('>', ' ', '/')[0];
            var r = Array.IndexOf(PropertyOrder, tag);
            if (r < 0) r = PropertyOrder.Length;
            if (r > rank) { at = j; break; }
        }
        _doc.Lines.Insert(at, line);
    }

    /// <summary>Doda vrstico vezave v neposredni &lt;Binding&gt; blok kontrole (ga po potrebi ustvari).</summary>
    public void AddBinding(string bindingXml)
    {
        var open = PropIndent + "<Binding>";
        for (var j = Start + 1; j < End; j++)
            if (_doc.Lines[j] == open) { _doc.Lines.Insert(j + 1, PropIndent + "  " + bindingXml); return; }
        var at = End;
        for (var j = Start + 1; j < End; j++)
            if (_doc.Lines[j] == PropIndent + "<DesignerAttributes>") { at = j; break; }
        _doc.Lines.InsertRange(at, new[] { open, PropIndent + "  " + bindingXml, PropIndent + "</Binding>" });
    }
}
