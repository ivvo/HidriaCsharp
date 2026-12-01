using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Avhmi;

namespace AuroraVisionGenerator.Core.Validation;

public enum IssueSeverity { Error, Warning }

public sealed record ValidationIssue(IssueSeverity Severity, string Message)
{
    public override string ToString() => $"{(Severity == IssueSeverity.Error ? "NAPAKA" : "OPOZORILO")}: {Message}";
}

/// <summary>
/// Statično preverjanje Aurora projekta (Aurora nima CLI – končna potrditev je vedno Program Issues v Aurori).
/// Pokrije napake, ki jih generator najlažje naredi: vezava HMI na neobstoječ makro/žico/global, podvojena imena,
/// žica z dvema izvoroma ali brez izvora v isti funkciji.
/// </summary>
public static class ProjectValidator
{
    private static readonly Regex ProducerRx = new(@"^\t+out[\w.]*: (?<wire>con_\w+)$", RegexOptions.Compiled);
    private static readonly Regex WireRx = new(@"\bcon_\w+\b", RegexOptions.Compiled);
    private static readonly Regex CaseLabelRx = new(@"^(?!section )(?!\t)\S.*:$", RegexOptions.Compiled);
    private static readonly Regex ViewRefRx = new(@"(?:Macro|Start)=""(\w+)""", RegexOptions.Compiled);

    public static List<ValidationIssue> Validate(AvcodeDocument code, AvhmiDocument hmi, string? avviewText = null)
    {
        var issues = new List<ValidationIssue>();
        var functions = new Dictionary<string, AvcodeFunction>();
        foreach (var f in code.Functions)
            if (!functions.TryAdd(f.Name, f)) issues.Add(new(IssueSeverity.Error, $"funkcija {f.Name} je definirana večkrat"));
        var globals = new HashSet<string>();
        foreach (var g in code.Globals)
            if (!globals.Add(g.Name)) issues.Add(new(IssueSeverity.Error, $"global {g.Name} je deklariran večkrat"));
        var wiresByFunction = functions.ToDictionary(kv => kv.Key, kv => kv.Value.Wires.ToHashSet());

        // HMI vezave
        foreach (var b in hmi.Bindings)
        {
            if (b.Kind == "Event")
            {
                var h = b.Get("Handler");
                if (h == null || !functions.ContainsKey(h)) issues.Add(new(IssueSeverity.Error, $".avhmi vrstica {b.Line + 1}: Event Handler {h} ne obstaja"));
                continue;
            }
            var variable = b.Get("Variable");
            if (variable == null) continue;
            var macro = b.Get("Macro");
            if (macro != null)
            {
                if (!functions.ContainsKey(macro)) { issues.Add(new(IssueSeverity.Error, $".avhmi vrstica {b.Line + 1}: Macro {macro} ne obstaja ({variable})")); continue; }
                if (variable.StartsWith("con_") && !wiresByFunction[macro].Contains(variable))
                    issues.Add(new(IssueSeverity.Error, $".avhmi vrstica {b.Line + 1}: žica {variable} ni v makru {macro}"));
            }
            else if (!globals.Contains(variable))
                issues.Add(new(IssueSeverity.Error, $".avhmi vrstica {b.Line + 1}: {b.Kind} {b.Get("Property")} → global {variable} ne obstaja"));
        }

        // enolična imena kontrol
        foreach (var grp in hmi.Controls.GroupBy(c => c.Name).Where(g => g.Count() > 1))
            issues.Add(new(IssueSeverity.Error, $".avhmi: ime kontrole {grp.Key} ni enolično ({grp.Count()}x)"));

        // žice: en izvor na obseg (step-case je svoj obseg), uporabljena žica mora imeti izvor
        foreach (var f in functions.Values)
        {
            // Funkcija brez "step" je v Aurori Task: stanje filtrov se ob vsakem klicu ponastavi → prev() vedno vrne začetno
            // vrednost (zaznava spremembe nikoli ne sproži; napaka iz testa 1. 12. 2026: PLC trigger v Station1Update).
            if (!f.IsStep && !f.IsWorkerTask && f.Body.Any(l => !l.TrimStart().StartsWith("//") && l.Contains("prev(")))
                issues.Add(new(IssueSeverity.Error, $"{f.Name}: prev() v funkciji brez \"step\" ne ohrani stanja med klici (dodaj step)"));
            foreach (var scope in Scopes(f))
            {
                var produced = new Dictionary<string, int>();
                var producedAt = new Dictionary<string, int>();
                for (var i = 0; i < scope.Count; i++)
                {
                    var m = ProducerRx.Match(scope[i]);
                    if (!m.Success) continue;
                    var w0 = m.Groups["wire"].Value;
                    produced[w0] = produced.GetValueOrDefault(w0) + 1;
                    producedAt.TryAdd(w0, i);
                }
                foreach (var kv in produced.Where(kv => kv.Value > 1))
                    issues.Add(new(IssueSeverity.Error, $"{f.Name}: žica {kv.Key} ima {kv.Value} izvore"));
                // Aurora: izvor žice mora biti v besedilu PRED vsemi porabniki ("Found invalid data source" + "Identifier … is already in use").
                var reported = new HashSet<string>();
                for (var i = 0; i < scope.Count; i++)
                {
                    if (scope[i].TrimStart().StartsWith("//") || ProducerRx.IsMatch(scope[i])) continue;
                    foreach (Match m in WireRx.Matches(scope[i]))
                        if (producedAt.TryGetValue(m.Value, out var at) && at > i && reported.Add(m.Value))
                            issues.Add(new(IssueSeverity.Error, $"{f.Name}: žica {m.Value} je uporabljena pred svojim izvorom"));
                }
                foreach (var w in scope.Where(l => !l.TrimStart().StartsWith("//")).SelectMany(l => WireRx.Matches(l).Select(m => m.Value)).Distinct())
                    if (!produced.ContainsKey(w))
                        issues.Add(new(IssueSeverity.Error, $"{f.Name}: žica {w} se uporablja, a nima izvora"));
            }
        }

        // .avview (predogled) – samo opozorila
        if (avviewText != null)
            foreach (Match m in ViewRefRx.Matches(avviewText))
                if (!functions.ContainsKey(m.Groups[1].Value))
                    issues.Add(new(IssueSeverity.Warning, $".avview: makro {m.Groups[1].Value} ne obstaja (samo predogled)"));

        return issues;
    }

    /// <summary>Telo funkcije, razdeljeno na obsege po oznakah primerov step-funkcije (False:, True:, "X":, default:).</summary>
    private static IEnumerable<List<string>> Scopes(AvcodeFunction f)
    {
        var current = new List<string>();
        foreach (var l in f.Body)
        {
            if (f.IsStep && CaseLabelRx.IsMatch(l) && !l.StartsWith("catch "))
            {
                if (current.Count > 0) yield return current;
                current = new List<string>();
                continue;
            }
            current.Add(l);
        }
        if (current.Count > 0) yield return current;
    }
}
