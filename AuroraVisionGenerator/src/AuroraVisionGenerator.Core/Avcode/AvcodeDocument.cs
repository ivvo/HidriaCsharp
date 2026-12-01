using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Text;

namespace AuroraVisionGenerator.Core.Avcode;

/// <summary>
/// .avcode program, razčlenjen na zaporedje elementov (globali, funkcije, ostale vrstice).
/// Vsak element hrani svoje izvirne vrstice, zato je zapis nazaj bajt za bajtom enak izvirniku,
/// dokler elementov ne spremenimo.
/// </summary>
public sealed class AvcodeDocument
{
    private static readonly Regex GlobalRx = new(@"^extern public (?<type>\S+) (?<name>\w+)(?: = (?<value>.*))?$", RegexOptions.Compiled);
    private static readonly Regex QueueRx = new(@"^queue<(?<size>\d+)> public (?<type>\S+) (?<name>\w+)(?: = (?<value>.*))?$", RegexOptions.Compiled);
    private static readonly Regex FunctionRx = new(@"^public (?<name>\w+)\((?<params>.*?)\)(?<step> step(?:\((?<stepOn>\w+)\))?)?$", RegexOptions.Compiled);

    public TextFile File { get; }
    public List<AvcodeItem> Items { get; } = new();

    private AvcodeDocument(TextFile file) { File = file; }

    public static AvcodeDocument Load(string path) => Parse(TextFile.Load(path));

    public static AvcodeDocument Parse(TextFile file)
    {
        var doc = new AvcodeDocument(file);
        var lines = file.Lines;
        var pendingDirectives = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.StartsWith("//:"))
            {
                pendingDirectives.Add(line);
                continue;
            }
            var fm = FunctionRx.Match(line);
            if (fm.Success)
            {
                if (i + 1 >= lines.Count || lines[i + 1] != "{")
                    throw new FormatException($".avcode vrstica {i + 2}: po glavi funkcije {fm.Groups["name"].Value} manjka '{{'.");
                var end = i + 2;
                while (end < lines.Count && lines[end] != "}") end++;
                if (end >= lines.Count)
                    throw new FormatException($".avcode: funkcija {fm.Groups["name"].Value} nima zaključnega '}}'.");
                var fn = new AvcodeFunction(
                    fm.Groups["name"].Value,
                    fm.Groups["params"].Value,
                    fm.Groups["step"].Success,
                    fm.Groups["stepOn"].Success ? fm.Groups["stepOn"].Value : null,
                    new List<string>(pendingDirectives),
                    lines.GetRange(i + 2, end - i - 2));
                pendingDirectives.Clear();
                doc.Items.Add(fn);
                i = end;
                continue;
            }
            FlushDirectives(doc, pendingDirectives);
            var gm = GlobalRx.Match(line);
            if (gm.Success)
            {
                doc.Items.Add(new AvcodeGlobal(line, gm.Groups["type"].Value, gm.Groups["name"].Value,
                    gm.Groups["value"].Success ? gm.Groups["value"].Value : null, queueSize: null));
                continue;
            }
            var qm = QueueRx.Match(line);
            if (qm.Success)
            {
                doc.Items.Add(new AvcodeGlobal(line, qm.Groups["type"].Value, qm.Groups["name"].Value,
                    qm.Groups["value"].Success ? qm.Groups["value"].Value : null, int.Parse(qm.Groups["size"].Value)));
                continue;
            }
            doc.Items.Add(new AvcodeRawLine(line));
        }
        FlushDirectives(doc, pendingDirectives);
        return doc;
    }

    private static void FlushDirectives(AvcodeDocument doc, List<string> pending)
    {
        foreach (var d in pending) doc.Items.Add(new AvcodeRawLine(d));
        pending.Clear();
    }

    public IEnumerable<AvcodeFunction> Functions => Items.OfType<AvcodeFunction>();
    public IEnumerable<AvcodeGlobal> Globals => Items.OfType<AvcodeGlobal>();

    public AvcodeFunction? FindFunction(string name) => Functions.FirstOrDefault(f => f.Name == name);
    public AvcodeGlobal? FindGlobal(string name) => Globals.FirstOrDefault(g => g.Name == name);

    public TextFile ToTextFile()
    {
        var lines = new List<string>();
        foreach (var item in Items) lines.AddRange(item.ToLines());
        return new TextFile { HasBom = File.HasBom, NewLine = File.NewLine, Lines = lines };
    }

    public void Save(string path) => ToTextFile().Save(path);
}

public abstract class AvcodeItem
{
    public abstract IEnumerable<string> ToLines();
}

public sealed class AvcodeRawLine : AvcodeItem
{
    public AvcodeRawLine(string text) { Text = text; }
    public string Text { get; set; }
    public override IEnumerable<string> ToLines() { yield return Text; }
}

/// <summary>Globalni parameter (<c>extern public</c>) ali čakalna vrsta (<c>queue&lt;N&gt; public</c>).</summary>
public sealed class AvcodeGlobal : AvcodeItem
{
    public AvcodeGlobal(string line, string type, string name, string? value, int? queueSize)
    {
        Line = line; Type = type; Name = name; Value = value; QueueSize = queueSize;
    }
    public string Line { get; set; }
    public string Type { get; }
    public string Name { get; }
    public string? Value { get; }
    public int? QueueSize { get; }
    public bool IsQueue => QueueSize.HasValue;
    public override IEnumerable<string> ToLines() { yield return Line; }
}

/// <summary>
/// Funkcija (makrofilter): direktive pred glavo (<c>//:USETYPE …</c>), glava, telo med <c>{</c> in <c>}</c>.
/// </summary>
public sealed class AvcodeFunction : AvcodeItem
{
    private static readonly Regex WireRx = new(@"\bcon_\w+\b", RegexOptions.Compiled);

    public AvcodeFunction(string name, string parameters, bool isStep, string? stepOn, List<string> directives, List<string> body)
    {
        Name = name; Parameters = parameters; IsStep = isStep; StepOn = stepOn; Directives = directives; Body = body;
    }

    public string Name { get; set; }
    public string Parameters { get; set; }
    public bool IsStep { get; set; }
    public string? StepOn { get; set; }
    public List<string> Directives { get; }
    public List<string> Body { get; }

    public string Header => $"public {Name}({Parameters})" + (IsStep ? (StepOn != null ? $" step({StepOn})" : " step") : "");

    /// <summary>Imena parametrov (npr. inImage, outResult2).</summary>
    public IReadOnlyList<(string Type, string Name)> ParameterList =>
        string.IsNullOrWhiteSpace(Parameters)
            ? Array.Empty<(string, string)>()
            : Parameters.Split(", ").Select(p =>
            {
                var t = p.Trim();
                var sp = t.LastIndexOf(' ');
                return (t[..sp], t[(sp + 1)..]);
            }).ToList();

    public bool IsEventHandler => Directives.Contains("//:USETYPE EVENTHANDLER");
    public bool IsWorkerTask => Directives.Contains("//:USETYPE WORKERTASK");

    public IEnumerable<string> Wires => Body.SelectMany(l => WireRx.Matches(l).Select(m => m.Value)).Distinct();

    public override IEnumerable<string> ToLines()
    {
        foreach (var d in Directives) yield return d;
        yield return Header;
        yield return "{";
        foreach (var l in Body) yield return l;
        yield return "}";
    }
}
