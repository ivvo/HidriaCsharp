using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Avhmi;
using AuroraVisionGenerator.Core.Model;
using static AuroraVisionGenerator.Core.Generation.StationText;

namespace AuroraVisionGenerator.Core.Generation;

/// <summary>
/// Generira .avhmi za N postaj: kontrole, ki v imenu nosijo Station1 (in njihov starš ne), se klonirajo s
/// Station1 → StationK; vezave v klonih kažejo na klonirane makre/globale. Postavitev: stran postaje in zavihek
/// se samo dodata, nav gumbi se zložijo pod obstoječe, kartice se zložijo navpično, vrstice DB v kartici
/// Podatkovni bloki se dodajo pod obstoječe (kartica zraste, kartice pod njo se zamaknejo).
/// </summary>
public static class AvhmiGenerator
{
    private const int CardGap = 10;
    private const int DbRowStep = 60;

    public static void Generate(AvhmiDocument doc, VisionProject model)
    {
        var n = model.Stations.Count;
        if (n > 1) CloneStations(doc, n);
        ResultGenerator.ApplyAvhmi(doc, model);
        if (n > 1 || model.Stations.Any(s => s.Results.Count != ResultGenerator.TemplateResults))
        {
            // Zavihki, kjer vsebina preseže višino, dobijo drsnik.
            foreach (var page in doc.Controls.Where(c => c.Tag == "TabPage" && c.Name.StartsWith("SettingsTabPage")).ToList()) EnableScrollIfOverflow(doc, page);
        }
        if (doc.FindControl("ButtonsPanel") is { } bp && n > 1)
        {
            // AutoSize=True (predloga) raztegne pas, ko so ob zagonu vidni vsi gumbi (tudi skriti "classic"):
            // pri 3 postajah 10 × 100 px > 876 → spodaj zasidrana Log/Nastavitve padeta pod rob okna.
            bp.SetProperty("AutoSize", "False");
            // Nav pas: drsenje, ko je postaj veliko.
            if (n > 5) doc.GetControl("ButtonsPanel").SetProperty("AutoScroll", "True");
        }
        ApplyTexts(doc, model);
    }

    private static void CloneStations(AvhmiDocument doc, int n)
    {
        var controls = doc.Controls.ToList();
        var roots = controls.Where(c => MentionsStation1(c.Name) && !(Parent(controls, c) is { } p && MentionsStation1(p.Name)))
            .OrderByDescending(c => c.Start).ToList();
        var dbCard = (string?)null;
        var dbRows = 0;
        foreach (var root in roots)
        {
            if (root.Name == "NavStation1Classic") continue; // obdelan skupaj z NavStation1
            if (root.Name == "NavStation1")
            {
                var classic = doc.GetControl("NavStation1Classic");
                if (classic.Start != root.End + 1) throw new InvalidDataException("Predloga: NavStation1Classic mora slediti NavStation1.");
                // Dock=Top: kasnejši v XML je višje na zaslonu → postaja k mora biti PRED postajo k-1.
                var lines = new List<string>();
                for (var k = n; k >= 2; k--)
                {
                    lines.AddRange(CloneLines(root, k, dy: 0));
                    lines.AddRange(CloneLines(classic, k, dy: 0));
                }
                doc.Lines.InsertRange(root.Start, lines);
                continue;
            }
            var parent = Parent(controls, root);
            int step = 0;
            if (parent?.Name == "SettingsCardCommDB") { step = DbRowStep; dbCard = parent.Name; dbRows++; }
            else if (root.Tag == "Panel" && Size(root) is { } sz) step = sz.H + CardGap; // kartica na zavihku
            var all = new List<string>();
            for (var k = 2; k <= n; k++) all.AddRange(CloneLines(root, k, dy: step * (k - 1)));
            doc.Lines.InsertRange(root.End + 1, all);
        }

        // Kartica Podatkovni bloki zraste za vrstice novih postaj; kartice pod njo se zamaknejo.
        if (dbCard != null && dbRows > 0) GrowAndShift(doc, dbCard, DbRowStep * (n - 1));
    }

    private static List<string> CloneLines(AvhmiControl c, int k, int dy) => CloneLines(c, l => ToStation(l, k), dy);

    /// <summary>Kopija kontrole (vrstice XML) z zamenjavo besedila (razen &lt;Data&gt;) in zamikom Location.Y.</summary>
    internal static List<string> CloneLines(AvhmiControl c, Func<string, string> map, int dy)
    {
        var lines = c.BlockLines.Select(l => l.Contains("<Data>") ? l : map(l)).ToList();
        if (dy != 0)
        {
            var locLine = c.PropIndent + "<Location>";
            var i = lines.FindIndex(l => l.StartsWith(locLine));
            if (i >= 0)
            {
                var m = Regex.Match(lines[i], @"<Location>(-?\d+), (-?\d+)</Location>");
                lines[i] = $"{c.PropIndent}<Location>{m.Groups[1].Value}, {int.Parse(m.Groups[2].Value) + dy}</Location>";
            }
        }
        return lines;
    }

    private static AvhmiControl? Parent(IReadOnlyList<AvhmiControl> all, AvhmiControl c) =>
        all.Where(p => p.Start < c.Start && p.End > c.End).OrderByDescending(p => p.Start).FirstOrDefault();

    internal static (int X, int Y)? Location(AvhmiControl c) => ParsePair(c.GetProperty("Location"));
    internal static (int W, int H)? Size(AvhmiControl c) => ParsePair(c.GetProperty("Size"));
    private static (int, int)? ParsePair(string? v)
    {
        if (v == null) return null;
        var p = v.Split(',');
        return (int.Parse(p[0].Trim()), int.Parse(p[1].Trim()));
    }

    internal static void GrowAndShift(AvhmiDocument doc, string cardName, int delta)
    {
        var card = doc.GetControl(cardName);
        var (cx, cy) = Location(card)!.Value;
        var (cw, ch) = Size(card)!.Value;
        card.SetProperty("Size", $"{cw}, {ch + delta}");
        var all = doc.Controls.ToList();
        card = doc.GetControl(cardName);
        var parent = Parent(all, card);
        foreach (var sib in all.Where(s => parent != null && Parent(all, s)?.Start == parent.Start && s.Name != cardName).Select(s => s.Name).ToList())
        {
            var s = doc.GetControl(sib);
            if (Location(s) is not { } loc || Size(s) is not { } sz) continue;
            // kontrola, sidrana samo spodaj (npr. panel Proizvodnja na dnu stranskega panela), ostane na dnu – zamik bi jo odrezal
            var anchor = s.GetProperty("Anchor") ?? "";
            if (anchor.Contains("Bottom") && !anchor.Contains("Top")) continue;
            var overlapsX = loc.X < cx + cw && loc.X + sz.W > cx;
            if (overlapsX && loc.Y >= cy + ch) s.SetProperty("Location", $"{loc.X}, {loc.Y + delta}");
        }
    }

    private static void EnableScrollIfOverflow(AvhmiDocument doc, AvhmiControl stale)
    {
        var page = doc.GetControl(stale.Name); // vrstice se lahko zamaknejo (AutoScroll na prejšnjem zavihku)
        if (Size(page) is not { } ps) return;
        var all = doc.Controls.ToList();
        var bottom = all.Where(c => Parent(all, c)?.Start == page.Start)
            .Select(c => (Location(c), Size(c))).Where(t => t.Item1 != null && t.Item2 != null)
            .Select(t => t.Item1!.Value.Y + t.Item2!.Value.H).DefaultIfEmpty(0).Max();
        if (bottom > ps.H) doc.GetControl(page.Name).SetProperty("AutoScroll", "True");
    }

    // ---------- napisi (designer / rezerva; med delovanjem jih prepiše jezikovna datoteka) ----------
    private static void ApplyTexts(AvhmiDocument doc, VisionProject model)
    {
        if (doc.FindControl("ProjectName") is { } pn && pn.GetProperty("Text") != model.Name) pn.SetProperty("Text", Escape(model.Name));
        for (var i = 0; i < model.Stations.Count; i++)
        {
            var k = i + 1;
            var s = model.Stations[i];
            var rx = new Regex($@"Station{k}(?!\d)");
            foreach (var c in doc.Controls.Where(c => rx.IsMatch(c.Name)).Select(c => c.Name).ToList())
            {
                var ctl = doc.GetControl(c);
                var t = ctl.GetProperty("Text");
                if (t == null) continue;
                var nt = ReplaceDisplayName(t, s, k);
                if (c == $"NavStation{k}" || c == $"NavStation{k}Classic") nt = IsCustomName(s, k) ? Escape(s.DisplayName) : t;
                var rm = Regex.Match(c, $@"^SettingsStation{k}Result(\d+)Label$");
                if (rm.Success && int.Parse(rm.Groups[1].Value) - 1 is var r && r < s.Results.Count) nt = Escape(ResultLabel(r + 1, s.Results[r]));
                if (nt != t) ctl.SetProperty("Text", nt);
            }
            SetResultColumns(doc, $"Station{k}ResultsLogView", s);
        }
    }

    /// <summary>Stolpci tabele rezultatov: rezultat 1 = stolpec 7 (indeks 6), rezultati ≥ 2 od stolpca 9 (indeks 8) naprej.</summary>
    private static void SetResultColumns(AvhmiDocument doc, string gridName, StationModel s)
    {
        var grid = doc.FindControl(gridName);
        if (grid == null) return;
        var names = new List<int>();
        for (var i = grid.Start; i <= grid.End; i++)
            if (Regex.IsMatch(doc.Lines[i], @"^\s+<Name>.*</Name>$") && doc.Lines[i].Length - doc.Lines[i].TrimStart().Length > grid.PropIndent.Length) names.Add(i);
        void Set(int col, ResultModel res)
        {
            if (col >= names.Count) return;
            var line = doc.Lines[names[col]];
            var indent = line[..(line.Length - line.TrimStart().Length)];
            var cur = Regex.Match(line, @"<Name>(.*)</Name>").Groups[1].Value;
            var want = Escape(ResultCaption(res));
            if (cur != want) doc.Lines[names[col]] = $"{indent}<Name>{want}</Name>";
        }
        if (s.Results.Count > 0) Set(6, s.Results[0]);
        for (var r = 1; r < s.Results.Count; r++) Set(7 + r, s.Results[r]);
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
