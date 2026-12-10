using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Model;
using static AuroraVisionGenerator.Core.Generation.StationText;

namespace AuroraVisionGenerator.Core.Generation;

/// <summary>
/// Generira .avcode za N postaj iz predloge (AVG_SPEC.md §4.1):
/// globali in funkcije s "Station1" v imenu se klonirajo (Station1 → StationK);
/// v skupnih funkcijah se podvojijo bloki (med praznimi vrsticami), ki omenjajo Station1;
/// mešana mesta (aktivna stran v HmiMain, korenski seznam skupin v SettingsSaveAll) se zgradijo na novo.
/// </summary>
public static class AvcodeGenerator
{
    private static readonly Regex ProducerRx = new(@"^\t+out[\w.]*: (con_\w+)$", RegexOptions.Compiled);
    private static readonly Regex WireRx = new(@"\bcon_\w+\b", RegexOptions.Compiled);

    public static void Generate(AvcodeDocument doc, VisionProject model)
    {
        var n = model.Stations.Count;
        CloneGlobals(doc, n);
        CloneFunctions(doc, n);
        foreach (var f in doc.Functions.Where(f => !MentionsStation1(f.Name)).ToList())
            CloneSharedBlocks(f, n);
        BuildActiveStationExpression(doc, n);
        BuildSettingsRoot(doc, n);
        ResultGenerator.ApplyAvcode(doc, model);
        ApplyModelValues(doc, model);
        if (model.Threading == StationThreading.SingleThread) ApplySingleThread(doc, n);
    }

    // ---------- niti postaj ----------
    /// <summary>Čakanje na trigger v StationKMainLoop v načinu ene niti (ms): kratko, da postaje pridejo hitro na vrsto.</summary>
    public const int SingleThreadTriggerWaitMs = 20;

    /// <summary>
    /// Način ene niti (kot SingleThread v primeru Aurore "Two-camera application"): niti StationKTask se odstranijo,
    /// nova nit StationsTask v zanki po vrsti kliče Station1MainLoop … StationNMainLoop; vsaka postaja čaka trigger le
    /// SingleThreadTriggerWaitMs (predloga: 1000 ms). Preverjanje kamere je v predlogi časovno omejeno (~1 s, Station1LastCheckTime).
    /// </summary>
    private static void ApplySingleThread(AvcodeDocument doc, int n)
    {
        var task1 = doc.FindFunction("Station1Task") ?? throw new InvalidDataException("Predloga: funkcija Station1Task ne obstaja.");
        if (!task1.IsWorkerTask) throw new InvalidDataException("Predloga: Station1Task ni WORKERTASK.");
        var loopAt = task1.Body.FindIndex(l => l.TrimStart().StartsWith("//:HIDDENPORT[inDelay]") || l == "\tLoop");
        if (loopAt < 0) throw new InvalidDataException("Predloga: Station1Task nima bloka Loop.");

        var body = new List<string> { "\t//Postaje po vrsti v eni niti (nacin SingleThread generatorja AVG). Vsaka caka trigger najvec " + SingleThreadTriggerWaitMs + " ms." };
        for (var k = 1; k <= n; k++) body.AddRange(new[] { $"\tStation{k}MainLoop", "\t(", "\t)", "" });
        body.AddRange(task1.Body.Skip(loopAt));
        var directives = task1.Directives.Select(d => d.StartsWith("//:TIP")
            ? $"//:TIP Skupna nit vseh postaj (WORKERTASK, način ene niti): v zanki po vrsti kliče Station1MainLoop … Station{n}MainLoop; vsaka postaja čaka trigger največ {SingleThreadTriggerWaitMs} ms in med čakanjem (največ ~1x na sekundo) preverja kamero."
            : d).ToList();
        var at = doc.Items.IndexOf(task1);
        doc.Items[at] = new AvcodeFunction("StationsTask", task1.Parameters, task1.IsStep, task1.StepOn, directives, body);

        for (var k = 2; k <= n; k++)
        {
            var t = doc.FindFunction($"Station{k}Task") ?? throw new InvalidDataException($"Station{k}Task ne obstaja.");
            var i = doc.Items.IndexOf(t);
            doc.Items.RemoveAt(i);
            if (i > 0 && doc.Items[i - 1] is AvcodeRawLine { Text: "" }) doc.Items.RemoveAt(i - 1);
        }

        for (var k = 1; k <= n; k++)
        {
            var f = doc.FindFunction($"Station{k}MainLoop") ?? throw new InvalidDataException($"Station{k}MainLoop ne obstaja.");
            var peek = f.Body.FindIndex(l => l == "\tqueue Peek_Timeout");
            var wait = peek < 0 ? -1 : f.Body.FindIndex(peek, l => l == "\t\tinTimeout: 1000");
            if (wait < 0) throw new InvalidDataException($"Predloga: Station{k}MainLoop nima queue Peek_Timeout z inTimeout: 1000.");
            f.Body[wait] = $"\t\tinTimeout: {SingleThreadTriggerWaitMs}";
            for (var d = 0; d < f.Directives.Count; d++)
                if (f.Directives[d].StartsWith("//:TIP")) f.Directives[d] = f.Directives[d].Replace("(do 1 s; v načinu ene niti 20 ms)", $"(do {SingleThreadTriggerWaitMs} ms, skupna nit StationsTask)");
        }
    }

    // ---------- globali in funkcije ----------
    private static void CloneGlobals(AvcodeDocument doc, int n)
    {
        for (var i = doc.Items.Count - 1; i >= 0; i--)
        {
            if (doc.Items[i] is not AvcodeGlobal g || !MentionsStation1(g.Name)) continue;
            var clones = Enumerable.Range(2, n - 1).Select(k => ParseGlobal(ToStation(g.Line, k))).ToList();
            doc.Items.InsertRange(i + 1, clones);
        }
    }

    internal static AvcodeGlobal ParseGlobal(string line)
    {
        var d = AvcodeDocument.Parse(new Text.TextFile { Lines = { line } });
        return d.Globals.Single();
    }

    private static void CloneFunctions(AvcodeDocument doc, int n)
    {
        for (var i = doc.Items.Count - 1; i >= 0; i--)
        {
            if (doc.Items[i] is not AvcodeFunction f || !MentionsStation1(f.Name)) continue;
            var clones = new List<AvcodeItem>();
            for (var k = 2; k <= n; k++)
            {
                clones.Add(new AvcodeRawLine(""));
                clones.Add(new AvcodeFunction(ToStation(f.Name, k), ToStation(f.Parameters, k), f.IsStep, f.StepOn,
                    f.Directives.Select(d => ToStation(d, k)).ToList(), f.Body.Select(l => ToStation(l, k)).ToList()));
            }
            doc.Items.InsertRange(i + 1, clones);
        }
    }

    // ---------- skupne funkcije: podvajanje blokov postaje ----------
    internal static List<List<string>> SplitBlocks(List<string> body)
    {
        var blocks = new List<List<string>> { new() };
        foreach (var l in body)
        {
            if (l.Length == 0) { blocks.Add(new List<string>()); continue; }
            blocks[^1].Add(l);
        }
        return blocks;
    }

    private static bool IsStationBlock(List<string> block) =>
        block.Any(l => !l.TrimStart().StartsWith("//") && MentionsStation1(l)) && !block.Any(l => l.Contains("Integer outStation = "));

    private static void CloneSharedBlocks(AvcodeFunction f, int n)
    {
        if (n < 2) return;
        var blocks = SplitBlocks(f.Body);
        if (!blocks.Any(IsStationBlock)) return;
        var produced = blocks.Where(IsStationBlock).SelectMany(b => b.Select(l => ProducerRx.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value)).ToHashSet();
        var result = new List<List<string>>();
        foreach (var b in blocks)
        {
            result.Add(b);
            if (!IsStationBlock(b)) continue;
            for (var k = 2; k <= n; k++)
            {
                var kk = k;
                var clone = b.Where(l => l.StartsWith("\t")) // oznake (section/case) se ne podvajajo
                    .Select(l => ToStation(l, kk))
                    .Select(l => Regex.Replace(l, @"^(\t+inStationIndex: )1$", "${1}" + kk))
                    .Select(l => WireRx.Replace(l, m => produced.Contains(m.Value) ? $"{m.Value}_s{kk}" : m.Value))
                    .ToList();
                result.Add(clone);
            }
        }
        f.Body.Clear();
        for (var i = 0; i < result.Count; i++)
        {
            if (i > 0) f.Body.Add("");
            f.Body.AddRange(result[i]);
        }
    }

    // ---------- HmiMain: aktivna stran (klik nav gumba → številka postaje) ----------
    private static void BuildActiveStationExpression(AvcodeDocument doc, int n)
    {
        var f = doc.FindFunction("HmiMain") ?? throw new InvalidDataException("Predloga: HmiMain ne obstaja.");
        var at = f.Body.FindIndex(l => l.Contains("Integer outStation = "));
        if (at < 0) throw new InvalidDataException("Predloga: v HmiMain ni izraza aktivne strani (Integer outStation).");
        var decl1 = f.Body.FindIndex(l => l == "\t\tBool inStation1Click");
        var decl2 = f.Body.FindIndex(l => l == "\t\tBool inStation1ClickC");
        var port1 = f.Body.FindIndex(l => l == "\t\tinStation1Click: HmiStation1ButtonClick");
        var port2 = f.Body.FindIndex(l => l == "\t\tinStation1ClickC: HmiStation1ButtonClickClassic");
        if (decl1 < 0 || decl2 < 0 || port1 < 0 || port2 < 0) throw new InvalidDataException("Predloga: HmiMain – manjkajo vhodi inStation1Click(C).");

        var formula = "((inLogClick or inLogClickC) ? 98 : ((inSettingsClick or inSettingsClickC) ? 99 : inHmiActiveStation))";
        for (var k = n; k >= 1; k--) formula = $"(inStation{k}Click or inStation{k}ClickC) ? {k} : " + (k == n ? formula : $"({formula})");
        f.Body[at] = $"\t\tInteger outStation = \"{formula}\"";
        // vstavljanje od spodaj navzgor, da indeksi ostanejo veljavni
        var inserts = new List<(int At, string[] Lines)>
        {
            (port2 + 1, Enumerable.Range(2, n - 1).Select(k => $"\t\tinStation{k}ClickC: HmiStation{k}ButtonClickClassic").ToArray()),
            (port1 + 1, Enumerable.Range(2, n - 1).Select(k => $"\t\tinStation{k}Click: HmiStation{k}ButtonClick").ToArray()),
            (decl2 + 1, Enumerable.Range(2, n - 1).Select(k => $"\t\tBool inStation{k}ClickC").ToArray()),
            (decl1 + 1, Enumerable.Range(2, n - 1).Select(k => $"\t\tBool inStation{k}Click").ToArray()),
        };
        foreach (var (pos, lines) in inserts.OrderByDescending(x => x.At)) f.Body.InsertRange(pos, lines);
    }

    // ---------- SettingsSaveAll: korenski seznam skupin ----------
    private static void BuildSettingsRoot(AvcodeDocument doc, int n)
    {
        var f = doc.FindFunction("SettingsSaveAll") ?? throw new InvalidDataException("Predloga: SettingsSaveAll ne obstaja.");
        var blocks = SplitBlocks(f.Body);
        bool IsRootAdd(List<string> b) => b.Any(l => l == "\tXml_AddChildNodes") && b.Any(l => Regex.IsMatch(l, @"^\t\tinParent: con_sv_root(add_\d+)?$"));
        var first = blocks.FindIndex(IsRootAdd);
        if (first < 0) throw new InvalidDataException("Predloga: v SettingsSaveAll ni korenskega Xml_AddChildNodes (con_sv_root).");
        var children = blocks.Where(IsRootAdd)
            .SelectMany(b => b.Select(l => Regex.Match(l, @"^\t\tinChild\d: (con_\w+)$")).Where(m => m.Success).Select(m => m.Groups[1].Value))
            .ToList();
        var stationIdx = children.IndexOf("con_sv_station1");
        if (stationIdx < 0) throw new InvalidDataException("Predloga: korenski seznam ne vsebuje con_sv_station1.");
        children.InsertRange(stationIdx + 1, Enumerable.Range(2, n - 1).Select(k => $"con_sv_station1_s{k}"));
        var comments = blocks[first].Where(l => l.TrimStart().StartsWith("//") && !l.TrimStart().StartsWith("//:")).ToList();

        var newBlocks = new List<List<string>>();
        var parent = "con_sv_root";
        var idx = 0;
        for (var i = 0; i < children.Count; i += 8)
        {
            idx++;
            var part = children.Skip(i).Take(8).ToList();
            var b = new List<string>();
            if (i == 0) b.AddRange(comments);
            b.Add("\tXml_AddChildNodes");
            b.Add("\t(");
            b.Add($"\t\tinParent: {parent}");
            for (var c = 1; c <= 8; c++) b.Add($"\t\tinChild{c}: {(c <= part.Count ? part[c - 1] : "Nil")}");
            parent = $"con_sv_rootadd_{idx}";
            b.Add($"\t\toutNode: {parent}");
            b.Add("\t)");
            newBlocks.Add(b);
        }
        blocks.RemoveAll(IsRootAdd);
        blocks.InsertRange(first, newBlocks);
        f.Body.Clear();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i > 0) f.Body.Add("");
            f.Body.AddRange(blocks[i]);
        }
        var save = f.Body.FindIndex(l => Regex.IsMatch(l, @"^\t\tinNode: con_sv_rootadd_\d+$"));
        if (save < 0) throw new InvalidDataException("Predloga: Xml_SaveFile ne bere con_sv_rootadd_*.");
        f.Body[save] = $"\t\tinNode: {parent}";
    }

    // ---------- vrednosti iz modela ----------
    private static void ApplyModelValues(AvcodeDocument doc, VisionProject model)
    {
        SetGlobal(doc, "CommunicationIpAddress", Literal(model.Plc.Ip));
        SetGlobal(doc, "CommunicationRack", model.Plc.Rack.ToString());
        SetGlobal(doc, "CommunicationSlot", model.Plc.Slot.ToString());
        SetGlobal(doc, "CommunicationHeartbeatDB", model.Plc.HeartbeatDb.ToString());
        for (var i = 0; i < model.Stations.Count; i++)
        {
            var k = i + 1;
            var s = model.Stations[i];
            SetGlobal(doc, $"CommunicationStation{k}WriteDB", s.WriteDb.ToString());
            SetGlobal(doc, $"CommunicationStation{k}ReadDB", s.ReadDb.ToString());
            SetGlobal(doc, $"Station{k}AcquisitionMode", Literal(s.AcquisitionMode == AcquisitionMode.GigECamera ? "GigE Camera" : "Directory"));
            SetGlobal(doc, $"Station{k}ImageFolder", string.IsNullOrWhiteSpace(s.ImageFolder) ? null : Literal(s.ImageFolder));
            SetGlobal(doc, $"Station{k}CameraAddress", string.IsNullOrWhiteSpace(s.CameraAddress) ? null : Literal(s.CameraAddress));
            for (var r = 0; r < s.Results.Count; r++)
            {
                var res = s.Results[r];
                SetGlobal(doc, $"Station{k}Result{r + 1}Lower", Real(res.Lower));
                SetGlobal(doc, $"Station{k}Result{r + 1}Upper", Real(res.Upper));
                SetGlobal(doc, $"Station{k}Result{r + 1}Decimals", res.Decimals.ToString());
                var (ymin, ymax) = ResultGenerator.GraphAxis(res);
                SetGlobal(doc, $"Station{k}Result{r + 1}YMin", Real(ymin));
                SetGlobal(doc, $"Station{k}Result{r + 1}YMax", Real(ymax));
            }
        }
    }

    private static void SetGlobal(AvcodeDocument doc, string name, string? value)
    {
        var g = doc.FindGlobal(name) ?? throw new InvalidDataException($"Predloga: global {name} ne obstaja.");
        g.Line = value == null ? $"extern public {g.Type} {name}" : $"extern public {g.Type} {name} = {value}";
    }
}
