using System.Globalization;
using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Model;

namespace AuroraVisionGenerator.Core.Generation;

/// <summary>Skupna pravila zamenjave za kloniranje postaje (predloga: Station1 = vzorec).</summary>
public static class StationText
{
    /// <summary>"Station1", ki mu ne sledi števka (da Station10 ostane nedotaknjen).</summary>
    public static readonly Regex Station1Rx = new(@"Station1(?!\d)", RegexOptions.Compiled);

    public static bool MentionsStation1(string line) => Station1Rx.IsMatch(line);

    public static string ToStation(string text, int k) => k == 1 ? text : Station1Rx.Replace(text, $"Station{k}");

    /// <summary>Privzeto prikazno ime postaje k (če ga uporabnik ne spremeni).</summary>
    public static string DefaultDisplayName(int k) => $"Postaja {k}";

    public static bool IsCustomName(StationModel s, int k) => s.DisplayName.Trim() != DefaultDisplayName(k);

    /// <summary>
    /// Zamenjava imena postaje v napisu. Predloga uporablja "Postaja 1" (SLO), "Station 1" in "Station1" (ENG/designer).
    /// Lastno ime nadomesti vse oblike; privzeto ime ohrani obliko jezika (Postaja k / Station k).
    /// </summary>
    public static string ReplaceDisplayName(string text, StationModel s, int k)
    {
        var custom = IsCustomName(s, k);
        text = Regex.Replace(text, @"Postaja 1(?!\d)", custom ? s.DisplayName : $"Postaja {k}");
        text = Regex.Replace(text, @"Station 1(?!\d)", custom ? s.DisplayName : $"Station {k}");
        return text;
    }

    public static string ResultLabel(int r, ResultModel res) => $"{r} – {ResultCaption(res)}";
    public static string ResultCaption(ResultModel res) => string.IsNullOrWhiteSpace(res.Unit) ? res.Name : $"{res.Name} [{res.Unit}]";

    public static string Real(double v) => v.ToString("F6", CultureInfo.InvariantCulture);

    /// <summary>Niz za .avcode literal (\ in " ubežana).</summary>
    public static string Literal(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
