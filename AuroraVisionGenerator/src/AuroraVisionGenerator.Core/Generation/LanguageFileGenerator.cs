using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Model;
using AuroraVisionGenerator.Core.Text;
using static AuroraVisionGenerator.Core.Generation.StationText;

namespace AuroraVisionGenerator.Core.Generation;

/// <summary>
/// Jezikovne datoteke Files\Lang\*.xml: element = ime kontrole. Ključi postaje (s Station1 v imenu) se klonirajo
/// za vsako postajo; ime postaje in imena rezultatov se vstavijo iz modela.
/// </summary>
public static class LanguageFileGenerator
{
    private static readonly Regex LineRx = new(@"^(?<indent>\s*)<(?<key>\w+)>(?<body>.*)</\k<key>>$", RegexOptions.Compiled);

    public static TextFile Generate(TextFile template, VisionProject model)
    {
        var lines = template.Lines;
        var end = lines.FindIndex(l => l.Trim() == "</Language>");
        if (end < 0) throw new InvalidDataException("Jezikovna datoteka nima </Language>.");
        var output = new List<string>();
        var stationLines = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == end)
            {
                for (var k = 2; k <= model.Stations.Count; k++)
                    output.AddRange(stationLines.SelectMany(l => StationLines(l, k, model.Stations[k - 1])));
            }
            var m = LineRx.Match(lines[i]);
            if (m.Success && MentionsStation1(m.Groups["key"].Value))
            {
                stationLines.Add(lines[i]);
                output.AddRange(StationLines(lines[i], 1, model.Stations[0]));
                continue;
            }
            if (m.Success && m.Groups["key"].Value == "ProjectName")
            {
                output.Add($"{m.Groups["indent"].Value}<ProjectName>{Escape(model.Name)}</ProjectName>");
                continue;
            }
            output.Add(lines[i]);
        }
        return new TextFile { HasBom = template.HasBom, NewLine = template.NewLine, Lines = output };
    }

    /// <summary>Vrstica postaje k; ključ rezultata 2 (vzorec) da vrstice za rezultate 2..R (ali nič pri R = 1).</summary>
    private static IEnumerable<string> StationLines(string line, int k, StationModel s)
    {
        var key = LineRx.Match(line).Groups["key"].Value;
        if (!ResultGenerator.MentionsR2(key)) return new[] { StationLine(line, k, s) };
        return Enumerable.Range(2, Math.Max(0, s.Results.Count - 1)).Select(r => StationLine(ResultGenerator.ToResult(line, r), k, s));
    }

    private static string StationLine(string line, int k, StationModel s)
    {
        var m = LineRx.Match(line);
        var key = ToStation(m.Groups["key"].Value, k);
        var body = m.Groups["body"].Value;
        var rm = Regex.Match(key, $@"^SettingsStation{k}Result(\d+)Label$");
        if (rm.Success && int.Parse(rm.Groups[1].Value) is var r && r <= s.Results.Count)
            body = Escape(ResultLabel(r, s.Results[r - 1]));
        else if (key == $"Station{k}ResultsLogView")
            body = ResultColumns(body, s);
        else if ((key == $"NavStation{k}" || key == $"NavStation{k}Classic") && IsCustomName(s, k))
            body = Escape(s.DisplayName);
        else
            body = ReplaceDisplayName(body, s, k);
        return $"{m.Groups["indent"].Value}<{key}>{body}</{key}>";
    }

    /// <summary>Stolpci tabele rezultatov (&lt;Col&gt;…): 6 fiksnih, rezultat 1, DMC, rezultati 2.. (tabela ima največ 16 stolpcev).</summary>
    private static string ResultColumns(string body, StationModel s)
    {
        var tpl = Regex.Matches(body, "<Col>(.*?)</Col>").Select(x => x.Groups[1].Value).ToList();
        if (tpl.Count != ResultGenerator.FixedColumns + 1) throw new InvalidDataException($"Jezikovna datoteka: tabela rezultatov mora imeti {ResultGenerator.FixedColumns + 1} stolpcev (ima {tpl.Count}).");
        var cols = tpl.Take(6).ToList();
        cols.Add(Escape(ResultCaption(s.Results[0])));
        cols.Add(tpl[7]);
        cols.AddRange(s.Results.Skip(1).Take(ResultGenerator.GridResults(s.Results.Count) - 1).Select(r => Escape(ResultCaption(r))));
        return string.Concat(cols.Select(c => $"<Col>{c}</Col>"));
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
