using System.Globalization;
using System.Text;
using AuroraVisionGenerator.Core.Model;

namespace AuroraVisionGenerator.Core.Generation.Plc;

/// <summary>En signal vmesnika strojni vid ↔ PLC (seznam signalov, tabele v navodilih).</summary>
public sealed record PlcSignal(string Station, string StationName, string Direction, int Db, string DbName, string Address, string Type, string Member, string Meaning);

/// <summary>
/// Postavitev PLC vmesnika (PREDLOG_PLC_STRUKTURA.md, AVG_SPEC §3.2): heartbeat DB na PLC; za vsako postajo par
/// WRITE (strojni vid → PLC) in READ (PLC → strojni vid) s fiksnimi odmiki; rezultat k na WRITE @4 + 4·(k−1).
/// Isti opis uporabljajo SCL, seznam signalov in navodila.
/// </summary>
public static class PlcLayout
{
    public const string HeartbeatDbName = "VISION_Heartbeat";
    public const string SystemDbName = "VISION_System";
    public const string FbName = "FB_Vision";
    public const string CycleFcName = "Vision_Cycle";
    public const int ReadDbLength = 72;
    public const int DmcOffset = 6;
    public const int DmcLength = 66;
    public const string ToPlc = "SV → PLC";
    public const string FromPlc = "PLC → SV";

    public static string Id(int k) => VisionProject.StationId(k - 1);
    public static string WriteDbName(int k) => $"VISION_{Id(k)}_Write";
    public static string ReadDbName(int k) => $"VISION_{Id(k)}_Read";
    public static string HmiDbName(int k) => $"VISION_{Id(k)}_HMI";
    public static string InstanceDbName(int k) => $"FB_Vision_{Id(k)}_DB";
    public static int WriteDbLength(int results) => 4 + 4 * results;
    public static int ResultOffset(int r) => 4 + 4 * (r - 1);

    public static string Num(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static string ResultMeaning(ResultModel r) =>
        $"{r.Name}{(string.IsNullOrWhiteSpace(r.Unit) ? "" : $" [{r.Unit}]")}, meje {Num(r.Lower)} … {Num(r.Upper)}, −1E9 = ni meritve";

    /// <summary>Kratko ime in opis signala za preprosto tabelo signalov (dokument PLC_signali).</summary>
    public static (string Name, string Text) Short(PlcSignal s) => s.Member switch
    {
        "Heartbeat.%X0" => ("Heartbeat.Offline", "1 = strojni vid nima povezave s PLC"),
        "Heartbeat.%X1" => ("Heartbeat.Live", "menja 0/1 vsakih 500 ms, dokler strojni vid teče"),
        "Heartbeat.%X2" => ("Heartbeat.Error", "1 = napaka komunikacije"),
        "TypeNo" => ("TypeNo", "številka tipa (recept); 0 = brez"),
        "ProgramNo" => ("ProgramNo", "številka programa (recept)"),
        "Trigger" => ("Trigger", "nova številka 1..254 sproži en zajem; 0 ali 255 = reset"),
        "Reserve_3..Reserve_5" => ("Reserve_3..5", "rezerva"),
        "DMC" => ("DMC", "koda kosa (ostanek $00)"),
        "TypeNo_Ack" => ("TypeNo_Ack", "= TypeNo, ko je recept naložen"),
        "ProgramNo_Ack" => ("ProgramNo_Ack", "= ProgramNo, ko je recept naložen"),
        "Status.%X0 (Ready)" => ("Status.Ready", "1 = pripravljen za zajem"),
        "Status.%X1 (Error)" => ("Status.Error", "1 = napaka (kamera, recept ali povezava)"),
        "Status.%X2 (PartBad)" => ("Status.PartBad", "1 = zadnji kos NOK"),
        "Trigger_Ack" => ("Trigger_Ack", "= Trigger, ko je zajem končan in so rezultati zapisani"),
        _ => (s.Member, s.Meaning),
    };

    public static List<PlcSignal> Signals(VisionProject m)
    {
        var list = new List<PlcSignal>();
        var hb = m.Plc.HeartbeatDb;
        void Hb(string adr, string member, string meaning) => list.Add(new("—", "skupno", ToPlc, hb, HeartbeatDbName, $"DB{hb}.{adr}", "Bool", member, meaning));
        Hb("DBX0.0", "Heartbeat.%X0", "Offline – strojni vid nima povezave s PLC");
        Hb("DBX0.1", "Heartbeat.%X1", "Live – menja stanje vsakih 500 ms, dokler strojni vid teče");
        Hb("DBX0.2", "Heartbeat.%X2", "Error – napaka komunikacije");
        for (var i = 0; i < m.Stations.Count; i++)
        {
            var k = i + 1;
            var s = m.Stations[i];
            var id = Id(k);
            var rd = s.ReadDb;
            var wr = s.WriteDb;
            void R(string adr, string type, string member, string meaning) => list.Add(new(id, s.DisplayName, FromPlc, rd, ReadDbName(k), $"DB{rd}.{adr}", type, member, meaning));
            void W(string adr, string type, string member, string meaning) => list.Add(new(id, s.DisplayName, ToPlc, wr, WriteDbName(k), $"DB{wr}.{adr}", type, member, meaning));
            R("DBB0", "Byte", "TypeNo", "Tip (recept); 0 = brez izbire");
            R("DBB1", "Byte", "ProgramNo", "Program (recept)");
            R("DBB2", "Byte", "Trigger", "Zahteva za inšpekcijo: nova številka 1..254 sproži en cikel; 0 ali 255 = reset");
            R("DBB3..5", "Byte", "Reserve_3..Reserve_5", "rezerva");
            R($"DBB{DmcOffset}..{DmcOffset + DmcLength - 1}", $"Array[0..{DmcLength - 1}] of Char", "DMC", "DMC / serijska številka kosa (ostanek $00); uporabi se za ime slike in v tabeli rezultatov");
            W("DBB0", "Byte", "TypeNo_Ack", "echo Type – recept naložen");
            W("DBB1", "Byte", "ProgramNo_Ack", "echo Program – recept naložen");
            W("DBX2.0", "Bool", "Status.%X0 (Ready)", "pripravljen: povezava, brez napake, recept naložen, kamera v redu, ni cikla v teku (med ciklom 0)");
            W("DBX2.1", "Bool", "Status.%X1 (Error)", "napaka: komunikacija, zastarela povezava, manjkajoč recept ali kamera");
            W("DBX2.2", "Bool", "Status.%X2 (PartBad)", "zadnji kos NOK (katerikoli rezultat izven mej ali brez meritve)");
            W("DBB3", "Byte", "Trigger_Ack", "potrditev (ack) = echo zahteve; zapisana ZADNJA, ko so Status in rezultati že v DB");
            for (var r = 1; r <= s.Results.Count; r++)
                W($"DBD{ResultOffset(r)}", "Real", $"Result[{r}]", ResultMeaning(s.Results[r - 1]));
        }
        return list;
    }

    /// <summary>Besedilo samo z ASCII znaki (komentarji v SCL viru; č → c, ° → deg …).</summary>
    public static string Ascii(string s)
    {
        s = s.Replace("°", "deg").Replace("…", "...").Replace("−", "-").Replace("–", "-").Replace("→", "->").Replace("·", "*");
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch < 128 ? ch : '?');
        }
        return sb.ToString();
    }
}
