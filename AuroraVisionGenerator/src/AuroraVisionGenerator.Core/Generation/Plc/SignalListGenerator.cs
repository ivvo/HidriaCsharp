using System.Text;
using AuroraVisionGenerator.Core.Model;

namespace AuroraVisionGenerator.Core.Generation.Plc;

/// <summary>Seznam signalov (CSV za Excel: UTF-8 z BOM, ločilo ";") – za PLC programerja in zagon.</summary>
public static class SignalListGenerator
{
    public static readonly string[] Header = { "Postaja", "Ime postaje", "Smer", "DB", "Blok", "Naslov", "Tip", "Član", "Pomen" };

    public static string Generate(VisionProject m)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(";", Header.Select(Csv))).Append("\r\n");
        foreach (var s in PlcLayout.Signals(m))
            sb.Append(string.Join(";", new[] { s.Station, s.StationName, s.Direction, s.Db.ToString(), s.DbName, s.Address, s.Type, s.Member, s.Meaning }.Select(Csv))).Append("\r\n");
        return sb.ToString();
    }

    private static string Csv(string v) => v.IndexOfAny(new[] { ';', '"', '\r', '\n' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
}
