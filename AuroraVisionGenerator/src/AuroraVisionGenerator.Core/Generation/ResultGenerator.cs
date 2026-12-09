using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Avhmi;
using AuroraVisionGenerator.Core.Model;
using static AuroraVisionGenerator.Core.Generation.StationText;

namespace AuroraVisionGenerator.Core.Generation;

/// <summary>
/// Število rezultatov na postajo (faza 2c). Predloga ima 2 rezultata; <b>rezultat 2 je vzorec</b> za rezultate 2..R:
/// vse, kar je rezultata 2, nosi v imenu žetona "Result2"/"result2" (globali, žice, porti, ključi), zato se za R ≥ 3
/// klonira (Result2 → ResultR), za R = 1 pa odstrani. Mešana mesta (izrazi, ki združujejo vse rezultate, veriga
/// otrok XML nastavitev, glava izvoza) se zgradijo na novo. Kliče se PO kloniranju postaj (deluje na StationK).
/// </summary>
public static class ResultGenerator
{
    public const int TemplateResults = 2;
    /// <summary>Stolpci tabele rezultatov do vključno DMC (rezultat 1 = 7., DMC = 8., rezultati ≥ 2 od 9. naprej).</summary>
    public const int FixedColumns = 8;
    /// <summary>DetailedListView ima Column1Items..Column16Items.</summary>
    public const int MaxGridColumns = 16;
    /// <summary>Največ rezultatov, ki jih pokaže tabela (ostali so v izvozu CSV, PLC in grafu).</summary>
    public const int MaxResultsInGrid = MaxGridColumns - FixedColumns + 1;
    /// <summary>Vrstice rezultatov na kartici Nastavitve → Meritev in graf.</summary>
    public const int SettingsRowStep = 30;
    /// <summary>Vrstice kartice »Zadnji rezultat« na strani postaje (panel ControlsStationK).</summary>
    public const int LastResultRowStep = 30;

    private static readonly Regex R2 = new(@"([Rr]esult)2(?!\d)", RegexOptions.Compiled);
    /// <summary>Indeksirani vhodi/izhodi izrazov, ki združujejo rezultate (inLower1/inLower2 …).</summary>
    private static readonly Regex IndexedR2 = new(@"\b(inResult|inLower|inUpper|outBad|inA|inYMin|inYMax|inLabel)2\b", RegexOptions.Compiled);
    private static readonly Regex DeclRx = new(@"^\t\t(?<type>\S+) (?<name>\w+)(?: = ""(?<f>.*)"")?$", RegexOptions.Compiled);
    private static readonly Regex PortRx = new(@"^\t\t(?<name>[\w.]+): (?<val>.*)$", RegexOptions.Compiled);

    public static bool MentionsR2(string s) => R2.IsMatch(s);
    public static string ToResult(string s, int r) => R2.Replace(s, "${1}" + r);
    /// <summary>Odmik rezultata r v WRITE DB (Real): @4 + 4·(r−1).</summary>
    public static int PlcOffset(int r) => 4 + 4 * (r - 1);
    public static int GridResults(int results) => Math.Min(results, MaxResultsInGrid);

    private static bool IsComment(string l) => l.TrimStart().StartsWith("//");
    private static bool IsPlainComment(string l) => IsComment(l) && !l.TrimStart().StartsWith("//:");
    private static bool IsCode(string l) => l.StartsWith("\t") && !IsComment(l);
    private static string Head(List<string> b) => b.FirstOrDefault(IsCode)?.Trim() ?? "";

    // =====================================================================================
    // .avcode
    // =====================================================================================
    public static void ApplyAvcode(AvcodeDocument doc, VisionProject model)
    {
        for (var i = 0; i < model.Stations.Count; i++)
        {
            var k = i + 1;
            var s = model.Stations[i];
            var n = s.Results.Count;
            var st = new Regex($@"Station{k}(?!\d)");
            if (n != TemplateResults)
            {
                ResultGlobals(doc, st, n);
                foreach (var f in doc.Functions.Where(f => st.IsMatch(f.Name)).ToList()) ResultFunction(f, n);
                if (n < 2)
                {
                    var left = doc.Functions.Where(f => st.IsMatch(f.Name)).SelectMany(f => f.Body.Where(IsCode).Append(f.Parameters).Select(l => (f.Name, l))).FirstOrDefault(x => MentionsR2(x.l));
                    if (left.l != null) throw new InvalidDataException($"Predloga: rezultat 2 ni v celoti odstranjen ({left.Name}: {left.l.Trim()}).");
                }
            }
            ApplyTexts(doc, k, s);
        }
    }

    private static void ResultGlobals(AvcodeDocument doc, Regex st, int n)
    {
        for (var j = doc.Items.Count - 1; j >= 0; j--)
        {
            if (doc.Items[j] is not AvcodeGlobal g || !st.IsMatch(g.Name) || !MentionsR2(g.Name)) continue;
            if (n < 2) { doc.Items.RemoveAt(j); continue; }
            doc.Items.InsertRange(j + 1, Enumerable.Range(3, n - 2).Select(r => AvcodeGenerator.ParseGlobal(ToResult(g.Line, r))));
        }
    }

    private static void ResultFunction(AvcodeFunction f, int n)
    {
        // parametri (npr. Real? outResult2)
        if (MentionsR2(f.Parameters))
        {
            var ps = new List<string>();
            foreach (var p in f.Parameters.Split(", "))
            {
                if (!MentionsR2(p)) { ps.Add(p); continue; }
                if (n < 2) continue;
                ps.Add(p);
                for (var r = 3; r <= n; r++) ps.Add(ToResult(p, r));
            }
            f.Parameters = string.Join(", ", ps);
        }

        var blocks = AvcodeGenerator.SplitBlocks(f.Body);
        var chainBlocks = RebuildChildChain(blocks, n);
        var changed = chainBlocks.Count > 0;
        var result = new List<List<string>>();
        foreach (var b in blocks)
        {
            if (chainBlocks.Contains(b)) { result.Add(b); continue; }
            var head = Head(b);
            var code = b.Where(IsCode).ToList();
            if (head == "expression")
            {
                var nb = ExpressionBlock(b, n, f.Name);
                if (nb != null) { result.Add(nb); changed = true; continue; }
                result.Add(b);
                continue;
            }
            if (!code.Any(MentionsR2)) { result.Add(b); continue; }
            changed = true;

            bool owned;
            if (head.StartsWith("parameters ") || Regex.IsMatch(head, @"^\w+ = ")) owned = true;
            else
            {
                var ports = code.Select(l => PortRx.Match(l)).Where(m => m.Success).ToList();
                var nameLines = ports.Count(m => MentionsR2(m.Groups["name"].Value));
                var valueOnly = ports.Count(m => !MentionsR2(m.Groups["name"].Value) && MentionsR2(m.Groups["val"].Value));
                if (nameLines > 0 && valueOnly > 0) throw new InvalidDataException($"Predloga ({f.Name}): blok {head} ima rezultat 2 hkrati v imenu porta in v vrednosti – ni jasno, ali je blok rezultata ali skupni.");
                if (code.Count(MentionsR2) != nameLines + valueOnly) throw new InvalidDataException($"Predloga ({f.Name}): blok {head} omenja rezultat 2 izven portov.");
                owned = valueOnly > 0;
            }

            if (owned)
            {
                // blok rezultata 2 → kloni za 3..n (ali odstrani)
                if (n < 2)
                {
                    var labels = b.Where(l => !l.StartsWith("\t") && l.Length > 0).ToList();
                    if (labels.Count > 0) result.Add(labels);
                    continue;
                }
                result.Add(b);
                for (var r = 3; r <= n; r++) result.Add(CloneOwnedBlock(b, r, f.Name));
            }
            else
            {
                // skupni blok (klic funkcije z več rezultati) → podvoji le porte rezultata 2
                var nb = new List<string>();
                foreach (var l in b)
                {
                    var m = PortRx.Match(l);
                    if (!IsCode(l) || !m.Success || !MentionsR2(m.Groups["name"].Value)) { nb.Add(l); continue; }
                    if (n < 2) continue;
                    nb.Add(l);
                    for (var r = 3; r <= n; r++) nb.Add(ToResult(l, r));
                }
                result.Add(nb);
            }
        }
        if (!changed) return;
        // izraz, katerega izhodna žica ni več uporabljena (npr. izbira grafa pri enem rezultatu) → odstrani
        foreach (var b in result.Where(b => Head(b) == "expression").ToList())
        {
            var outs = b.Select(l => PortRx.Match(l)).Where(m => m.Success && m.Groups["name"].Value.StartsWith("out") && m.Groups["val"].Value.StartsWith("con_"))
                .Select(m => m.Groups["val"].Value).ToList();
            if (outs.Count == 0) continue;
            var used = result.Where(o => !ReferenceEquals(o, b)).SelectMany(o => o).Any(l => outs.Any(w => System.Text.RegularExpressions.Regex.IsMatch(l, $@"\b{w}\b")));
            if (!used && outs.All(w => w.StartsWith("con_s1_graphsel"))) result.Remove(b);
        }
        f.Body.Clear();
        var first = true;
        foreach (var b in result)
        {
            if (!first) f.Body.Add("");
            f.Body.AddRange(b);
            first = false;
        }
    }

    private static List<string> CloneOwnedBlock(List<string> b, int r, string fn)
    {
        var clone = b.Where(l => l.StartsWith("\t") && !IsPlainComment(l)).Select(l => ToResult(l, r)).ToList();
        if (Head(b) == "HidriaPLCWriteFloat")
        {
            var at = clone.FindIndex(l => Regex.IsMatch(l, @"^\t\tinOffset: \d+$"));
            if (at < 0 || clone[at] != $"\t\tinOffset: {PlcOffset(2)}") throw new InvalidDataException($"Predloga ({fn}): pisanje rezultata 2 v PLC ni na odmiku {PlcOffset(2)}.");
            clone[at] = $"\t\tinOffset: {PlcOffset(r)}";
        }
        return clone;
    }

    /// <summary>Veriga Xml_AddChildNodes (največ 8 otrok na klic), ki vsebuje otroke rezultata 2 → zgradi na novo.</summary>
    private static List<List<string>> RebuildChildChain(List<List<string>> blocks, int n)
    {
        var chain = blocks.Select((b, i) => (b, i)).Where(x => Head(x.b) == "Xml_AddChildNodes").ToList();
        var childRx = new Regex(@"^\t\tinChild\d: (\S+)$");
        if (!chain.Any(x => x.b.Any(l => childRx.IsMatch(l) && MentionsR2(l)))) return new();
        string Port(List<string> b, string p) => b.Select(l => Regex.Match(l, $@"^\t\t{p}: (\S+)$")).First(m => m.Success).Groups[1].Value;
        for (var j = 1; j < chain.Count; j++)
            if (Port(chain[j].b, "inParent") != Port(chain[j - 1].b, "outNode"))
                throw new InvalidDataException("Predloga: bloki Xml_AddChildNodes z rezultatom 2 niso ena veriga.");
        var outRx = Regex.Match(Port(chain[0].b, "outNode"), @"^(.*?)(\d+)$");
        if (!outRx.Success) throw new InvalidDataException("Predloga: izhod verige Xml_AddChildNodes ni oblike <ime>_<št>.");

        var children = chain.SelectMany(x => x.b.Select(l => childRx.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value)).Where(c => c != "Nil").ToList();
        var group = children.Where(MentionsR2).ToList();
        var at = children.FindLastIndex(MentionsR2);
        var tail = children.Skip(at + 1).ToList();
        children = children.Take(at + 1).Where(c => n >= 2 || !MentionsR2(c)).ToList();
        for (var r = 3; r <= n; r++) children.AddRange(group.Select(c => ToResult(c, r)));
        children.AddRange(tail);

        var comments = chain[0].b.Where(IsComment).ToList();
        var parent = Port(chain[0].b, "inParent");
        var lastOld = Port(chain[^1].b, "outNode");
        var newBlocks = new List<List<string>>();
        for (var i = 0; i < children.Count; i += 8)
        {
            var part = children.Skip(i).Take(8).ToList();
            var b = new List<string>();
            if (i == 0) b.AddRange(comments);
            b.Add("\tXml_AddChildNodes");
            b.Add("\t(");
            b.Add($"\t\tinParent: {parent}");
            for (var c = 1; c <= 8; c++) b.Add($"\t\tinChild{c}: {(c <= part.Count ? part[c - 1] : "Nil")}");
            parent = $"{outRx.Groups[1].Value}{i / 8 + 1}";
            b.Add($"\t\toutNode: {parent}");
            b.Add("\t)");
            newBlocks.Add(b);
        }
        var firstAt = chain[0].i;
        foreach (var x in chain.OrderByDescending(x => x.i)) blocks.RemoveAt(x.i);
        blocks.InsertRange(firstAt, newBlocks);
        var lastRx = new Regex($@"\b{Regex.Escape(lastOld)}\b");
        for (var j = firstAt + newBlocks.Count; j < blocks.Count; j++)
            for (var l = 0; l < blocks[j].Count; l++) blocks[j][l] = lastRx.Replace(blocks[j][l], parent);
        return newBlocks;
    }

    /// <summary>Izrazi, ki združujejo rezultate. Vrne nov blok ali null, če izraz ni povezan z rezultati.</summary>
    private static List<string>? ExpressionBlock(List<string> b, int n, string fn)
    {
        var decls = b.Select(l => DeclRx.Match(l)).Where(m => m.Success).Select(m => m.Groups["name"].Value).ToHashSet();
        var isTable = decls.Contains("out9thColumn");
        bool IsResultName(string name) => MentionsR2(name) || IndexedR2.IsMatch(name) || name == "out9thColumn";
        var relevant = isTable || decls.Any(IsResultName) || b.Where(IsCode).Any(MentionsR2);
        if (!relevant) return null;
        var maxR = isTable ? GridResults(n) : n;

        string Clone(string l, int r)
        {
            l = IndexedR2.Replace(ToResult(l, r), m => m.Groups[1].Value + r);
            if (isTable)
            {
                var c = FixedColumns + r - 2; // indeks stolpca (0-based)
                l = l.Replace("out9thColumn", $"out{c + 1}thColumn").Replace("[][8]", $"[][{c}]");
            }
            return l;
        }

        var isBad = decls.Contains("outIsBad");
        var diag = decls.Contains("outSignal");
        var nb = new List<string>();
        var section = "";
        foreach (var l in b)
        {
            var t = l.Trim();
            if (l == "\t{" || l == "\t(") { section = t; nb.Add(l); continue; }
            if (l == "\t}" || l == "\t)") { section = ""; nb.Add(l); continue; }
            if (!IsCode(l) || section == "") { nb.Add(l); continue; }
            var name = section == "{" ? DeclRx.Match(l).Groups["name"].Value : PortRx.Match(l).Groups["name"].Value;
            if (IsResultName(name))
            {
                if (n < 2) continue;
                nb.Add(l);
                for (var r = 3; r <= maxR; r++) nb.Add(Clone(l, r));
                continue;
            }
            if (section == "(")
            {
                if (MentionsR2(l)) throw new InvalidDataException($"Predloga ({fn}): port izraza z rezultatom 2 ni prepoznan: {t}");
                nb.Add(l);
                continue;
            }
            var dm = DeclRx.Match(l);
            var formula = dm.Groups["f"].Success ? dm.Groups["f"].Value : null;
            string? Build(int nn)
            {
                if (isBad && name == "outIsBad") return IsBadFormula(nn);
                if (isBad && name == "outStatus") return $"({IsBadFormula(nn)}) ? \\\"FAIL\\\" : \\\"OK\\\"";
                if (formula == null) return null;
                if (name == "outArr" && formula.Contains("inA2")) return Nested("inA", nn);
                if ((name == "outYMin" || name == "outYMax") && formula.Contains($"in{name[3..]}2")) return Nested($"in{name[3..]}", nn);
                if (name == "outGraphList" && formula.Contains("inLabel2"))
                    return "{" + string.Join(", ", Enumerable.Range(1, nn).Select(r => $"inLabel{r}")) + "}";
                if ((name == "outLowerLine" || name == "outUpperLine") && formula.StartsWith("inArr * 0.0 + "))
                    return $"inArr * 0.0 + ({Nested(name == "outLowerLine" ? "inLower" : "inUpper", nn)})";
                if (name == "outResultsRow")
                {
                    if (!formula.EndsWith(", inResult2}")) throw new InvalidDataException($"Predloga ({fn}): vrstica rezultatov se ne konča z \", inResult2}}\".");
                    return formula[..^", inResult2}".Length] + string.Concat(Enumerable.Range(2, Math.Max(0, nn - 1)).Select(r => $", inResult{r}")) + "}";
                }
                if (diag && dm.Groups["type"].Value == "StringArray") return DiagArray(b, formula, nn);
                return null;
            }
            var rebuilt = Build(n);
            if (rebuilt != null)
            {
                var check = Build(TemplateResults);
                if (check != formula) throw new InvalidDataException($"Predloga ({fn}): izraz {name} se ne ujema s pravilom generatorja.\n predloga: {formula}\n pravilo:  {check}");
                nb.Add($"\t\t{dm.Groups["type"].Value} {name} = \"{rebuilt}\"");
                continue;
            }
            if (MentionsR2(l) || IndexedR2.IsMatch(l)) throw new InvalidDataException($"Predloga ({fn}): izraz {name} omenja rezultat 2, generator pa ga ne zna zgraditi.");
            nb.Add(l);
        }
        // pri enem rezultatu izbira (inSel) ni potrebna – neuporabljen vhod izraza Aurora javi kot opozorilo
        if (nb.Any(l => l == "\t\tInteger inSel") && !nb.Any(l => DeclRx.Match(l) is { Success: true } m && m.Groups["f"].Success && m.Groups["f"].Value.Contains("inSel")))
            nb.RemoveAll(l => l == "\t\tInteger inSel" || l.StartsWith("\t\tinSel: "));
        return nb;
    }

    private static string Cond(int r) => $"inResult{r} < inLower{r} or inResult{r} > inUpper{r}";
    private static string IsBadFormula(int n) => string.Join(" or ", Enumerable.Range(1, n).Select(r => $"({Cond(r)})"));

    /// <summary>(inSel == n) ? xn : (… ((inSel == 2) ? x2 : x1))</summary>
    private static string Nested(string prefix, int n)
    {
        var e = $"{prefix}1";
        for (var r = 2; r <= n; r++) e = $"(inSel == {r}) ? {prefix}{r} : " + (r == 2 ? e : $"({e})");
        return e;
    }

    /// <summary>Tabela signalov (Diagnostika): element rezultata 2 → elementi 2..n (naslov DBD = odmik rezultata).</summary>
    private static string DiagArray(List<string> b, string formula, int n)
    {
        var signal = DeclRx.Match(b.First(l => DeclRx.Match(l) is { Success: true } m && m.Groups["name"].Value == "outSignal")).Groups["f"].Value;
        var idx = SplitArray(signal).FindIndex(e => e == "\\\"Result2\\\"");
        if (idx < 0) throw new InvalidDataException("Predloga: tabela signalov nima elementa \"Result2\".");
        var items = SplitArray(formula);
        var tpl = items[idx];
        items.RemoveAt(idx);
        var add = Enumerable.Range(2, Math.Max(0, n - 1)).Select(r => ToResult(tpl, r).Replace($".DBD{PlcOffset(2)}", $".DBD{PlcOffset(r)}"));
        items.InsertRange(idx, add);
        return "{" + string.Join(", ", items) + "}";
    }

    /// <summary>Razdeli "{a, b, …}" na elemente na vrhnjem nivoju (upošteva \"…\" in oklepaje).</summary>
    private static List<string> SplitArray(string formula)
    {
        if (!formula.StartsWith("{") || !formula.EndsWith("}")) throw new InvalidDataException($"Izraz ni seznam: {formula}");
        var body = formula[1..^1];
        var items = new List<string>();
        var depth = 0;
        var inStr = false;
        var start = 0;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '\\' && i + 1 < body.Length && body[i + 1] == '"') { inStr = !inStr; i++; continue; }
            if (inStr) continue;
            if (body[i] is '(' or '{') depth++;
            else if (body[i] is ')' or '}') depth--;
            else if (body[i] == ',' && depth == 0) { items.Add(body[start..i].Trim()); start = i + 1; }
        }
        items.Add(body[start..].Trim());
        return items;
    }

    /// <summary>Napisi iz modela v kodi: privzeti napisi rezultatov (jezik) in glava izvoza CSV.</summary>
    private static void ApplyTexts(AvcodeDocument doc, int k, StationModel s)
    {
        if (doc.FindFunction($"Station{k}LanguageTexts") is { } lt)
        {
            for (var r = 1; r <= s.Results.Count; r++)
            {
                var at = lt.Body.FindIndex(l => l == $"\t\tinXPath: \"/Language/SettingsStation{k}Result{r}Label\"");
                if (at < 0 || at + 1 >= lt.Body.Count || !lt.Body[at + 1].StartsWith("\t\tinDefault: ")) continue;
                lt.Body[at + 1] = $"\t\tinDefault: {Literal(ResultLabel(r, s.Results[r - 1]))}";
            }
        }
        if (doc.FindFunction($"Station{k}ExportResults_Click") is { } ex)
        {
            var at = ex.Body.FindIndex(l => l.StartsWith("\t\tinValue: \";"));
            if (at < 0) throw new InvalidDataException($"Predloga: Station{k}ExportResults_Click nima glave stolpcev (inValue: \";…\").");
            var cols = Regex.Match(ex.Body[at], "^\t\tinValue: \"(.*)\"$").Groups[1].Value.Split(';').ToList();
            if (cols.Count < FixedColumns) throw new InvalidDataException("Predloga: glava izvoza ima premalo stolpcev.");
            var head = cols.Take(6).ToList();
            head.Add(ResultCaption(s.Results[0]));
            head.Add(cols[7]);
            head.AddRange(s.Results.Skip(1).Select(ResultCaption));
            ex.Body[at] = $"\t\tinValue: {Literal(string.Join(";", head))}";
        }
    }

    // =====================================================================================
    // .avhmi
    // =====================================================================================
    public static void ApplyAvhmi(AvhmiDocument doc, VisionProject model)
    {
        for (var i = 0; i < model.Stations.Count; i++)
        {
            var k = i + 1;
            var s = model.Stations[i];
            var n = s.Results.Count;
            if (n != TemplateResults)
            {
                SettingsRows(doc, k, n);
                LastResultRows(doc, k, n);
                GridColumns(doc, k, n);
            }
            // privzete vrednosti v poljih Nastavitev = model (sicer bi kontrola ob zagonu kazala vrednosti predloge)
            for (var r = 1; r <= n; r++)
            {
                var res = s.Results[r - 1];
                var (ymin, ymax) = GraphAxis(res);
                foreach (var (field, v) in new[] { ("Lower", res.Lower), ("Upper", res.Upper), ("Decimals", res.Decimals), ("YMin", ymin), ("YMax", ymax) })
                    if (doc.FindControl($"SettingsStation{k}Result{r}{field}") is { } c && c.GetProperty("Value") != Num(v))
                        c.SetProperty("Value", Num(v));
            }
        }
    }

    /// <summary>Privzeta os Y grafa rezultata: meje ± 10 % razpona (da sta črti mej vidni).</summary>
    public static (double Min, double Max) GraphAxis(ResultModel r)
    {
        var span = r.Upper - r.Lower;
        if (span <= 0) span = Math.Max(Math.Abs(r.Upper), 1);
        return (r.Lower - 0.1 * span, r.Upper + 0.1 * span);
    }

    private static string Num(double v) => Math.Round(v, 6).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private static void SettingsRows(AvhmiDocument doc, int k, int n)
    {
        var rowRx = new Regex($@"^SettingsStation{k}Result2[A-Z]\w*$");
        var rows = doc.Controls.Where(c => rowRx.IsMatch(c.Name)).OrderBy(c => c.Start).ToList();
        if (rows.Count == 0) throw new InvalidDataException($"Predloga: ni kontrol vrstice rezultata 2 (SettingsStation{k}Result2…).");
        var cardName = $"SettingsCardStation{k}Measure";
        var card = doc.GetControl(cardName);
        var ch = AvhmiGenerator.Size(card)!.Value.H;
        int Bottom(AvhmiControl c) => AvhmiGenerator.Location(c) is { } l && AvhmiGenerator.Size(c) is { } z ? l.Y + z.H : 0;
        var margin = ch - doc.Controls.Where(c => c.Start > card.Start && c.End < card.End).Select(Bottom).Max();
        if (n < 2)
        {
            foreach (var c in rows.OrderByDescending(c => c.Start)) doc.Lines.RemoveRange(c.Start, c.End - c.Start + 1);
            return;
        }
        var bottom = rows.Max(Bottom);
        var lines = new List<string>();
        for (var r = 3; r <= n; r++)
            foreach (var c in rows)
                lines.AddRange(AvhmiGenerator.CloneLines(c, x => ToResult(x, r), SettingsRowStep * (r - 2)));
        doc.Lines.InsertRange(rows.Max(c => c.End) + 1, lines);

        // kartica zraste, kartice pod njo se zamaknejo
        var need = bottom + SettingsRowStep * (n - 2) + Math.Max(margin, 10);
        if (need > ch) AvhmiGenerator.GrowAndShift(doc, cardName, need - ch);
    }

    /// <summary>
    /// Kartica »Zadnji rezultat« (stran postaje): vrstica rezultata 2 (StationKLastResult2Label/Value) je vzorec za 3..n,
    /// pri n = 1 se odstrani. Panel ControlsStationK zraste (ali se skrči), gumb Trigger pod njim se zamakne.
    /// </summary>
    private static void LastResultRows(AvhmiDocument doc, int k, int n)
    {
        var rowRx = new Regex($@"^Station{k}LastResult2[A-Z]\w*$");
        var rows = doc.Controls.Where(c => rowRx.IsMatch(c.Name)).OrderBy(c => c.Start).ToList();
        if (rows.Count == 0) throw new InvalidDataException($"Predloga: ni kontrol vrstice zadnjega rezultata 2 (Station{k}LastResult2…).");
        var panelName = $"ControlsStation{k}";
        if (n < 2)
        {
            foreach (var c in rows.OrderByDescending(c => c.Start)) doc.Lines.RemoveRange(c.Start, c.End - c.Start + 1);
            AvhmiGenerator.GrowAndShift(doc, panelName, -LastResultRowStep);
            return;
        }
        var lines = new List<string>();
        for (var r = 3; r <= n; r++)
            foreach (var c in rows)
                lines.AddRange(AvhmiGenerator.CloneLines(c, x => ToResult(x, r), LastResultRowStep * (r - 2)));
        doc.Lines.InsertRange(rows.Max(c => c.End) + 1, lines);
        AvhmiGenerator.GrowAndShift(doc, panelName, LastResultRowStep * (n - 2));
    }

    private static void GridColumns(AvhmiDocument doc, int k, int n)
    {
        var lines = doc.Lines;
        var gn = GridResults(n);
        // stolpci (Item DetailedListViewColumn) – 9. stolpec = rezultat 2
        var grid = doc.GetControl($"Station{k}ResultsLogView");
        var items = new List<(int Start, int End)>();
        for (var i = grid.Start; i <= grid.End; i++)
        {
            if (!lines[i].TrimStart().StartsWith("<Item type=\"HMI.Controls.DetailedListViewColumn\">")) continue;
            var indent = lines[i][..(lines[i].Length - lines[i].TrimStart().Length)];
            var e = i;
            while (lines[e] != indent + "</Item>") e++;
            items.Add((i, e));
            i = e;
        }
        if (items.Count != FixedColumns + 1) throw new InvalidDataException($"Predloga: tabela rezultatov Station{k} mora imeti {FixedColumns + 1} stolpcev (ima {items.Count}).");
        var (s9, e9) = items[^1];
        if (n < 2) lines.RemoveRange(s9, e9 - s9 + 1);
        else
        {
            var block = lines.GetRange(s9, e9 - s9 + 1);
            lines.InsertRange(e9 + 1, Enumerable.Range(3, Math.Max(0, gn - 2)).SelectMany(_ => block).ToList());
        }

        // vezava Column9Items (rezultat 2) → Column10Items … (največ Column16Items)
        grid = doc.GetControl($"Station{k}ResultsLogView");
        var bind = Enumerable.Range(grid.Start, grid.End - grid.Start + 1).Single(i => lines[i].Contains("Property=\"Column9Items\""));
        if (!lines[bind].Contains("Variable=\"con_s1_result2col\"")) throw new InvalidDataException($"Predloga: Column9Items tabele Station{k} ne kaže na con_s1_result2col.");
        if (n < 2) lines.RemoveAt(bind);
        else lines.InsertRange(bind + 1, Enumerable.Range(3, Math.Max(0, gn - 2)).Select(r =>
            ToResult(lines[bind], r).Replace("Column9Items", $"Column{FixedColumns + r - 1}Items")).ToList());
    }
}
