using AuroraVisionGenerator.Core.Generation.Plc;
using AuroraVisionGenerator.Core.Model;
using static AuroraVisionGenerator.Core.Generation.Plc.PlcLayout;

namespace AuroraVisionGenerator.Core.Generation.Docs;

/// <summary>Navodila projekta (AVG_SPEC §3.3): PLC navodila (DB-ji, uvoz v TIA, handshake, rezultati) in kratka HMI navodila.</summary>
public static class ProjectDocsGenerator
{
    public static DocBuilder PlcGuide(VisionProject m, string projectFile, string sclFile, string csvFile)
    {
        var d = new DocBuilder($"{m.Name} – PLC navodila (strojni vid)");
        d.P($"Generirano z AVG (Aurora Vision Generator), {DateTime.Now:d. M. yyyy}. Aurora projekt: `{projectFile}`. PLC vir: `{sclFile}`, seznam signalov: `{csvFile}`.");

        d.H(1, "1. Pregled");
        d.Table(new[] { "PLC", "Vrednost" }, new[]
        {
            Row("IP naslov", m.Plc.Ip), Row("Rack / Slot", $"{m.Plc.Rack} / {m.Plc.Slot}"),
            Row("Heartbeat DB", $"DB{m.Plc.HeartbeatDb} `{HeartbeatDbName}`"), Row("Število postaj", m.Stations.Count.ToString()),
        });
        d.Table(new[] { "Postaja", "Ime", "WRITE DB (SV → PLC)", "READ DB (PLC → SV)", "Rezultatov", "Dolžina WRITE DB", "HMI vmesnik" },
            m.Stations.Select((s, i) => Row(Id(i + 1), s.DisplayName, $"DB{s.WriteDb} `{WriteDbName(i + 1)}`", $"DB{s.ReadDb} `{ReadDbName(i + 1)}`",
                s.Results.Count.ToString(), $"{WriteDbLength(s.Results.Count)} B", $"`{HmiDbName(i + 1)}`")));
        d.P("Številke DB so že nastavljene v Aurora projektu (Nastavitve → Komunikacija) in jih je treba enako nastaviti v TIA.");

        d.H(1, "2. Uvoz v TIA Portal");
        d.Steps(
            $"Project tree → PLC → **External source files** → **Add new external file** → `{sclFile}`.",
            "Desni klik na datoteko → **Generate blocks from source**. Če bloki z istim imenom že obstajajo, potrdi prepis.",
            $"Vsakemu DB nastavi številko (Properties → General → Number, **Manual**) po tabeli spodaj. Pri `{HeartbeatDbName}` ter vseh `…_Write` in `…_Read` preveri **Optimized block access = OFF** (Aurora jih bere po odmikih).",
            "Odpri `…_Write` in preveri stolpec Offset: `Result[1]` = **4.0**.",
            $"OB1 `Main`: v prvi network povleci FC **`{CycleFcName}`** (brez parametrov).",
            "Compile → Software (rebuild all) → Download.");
        var blocks = new List<IReadOnlyList<string>> { Row(HeartbeatDbName, $"DB{m.Plc.HeartbeatDb}", "ne-optimiziran", "piše SAMO strojni vid") };
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            blocks.Add(Row(WriteDbName(k), $"DB{s.WriteDb}", "ne-optimiziran", "piše SAMO strojni vid"));
            blocks.Add(Row(ReadDbName(k), $"DB{s.ReadDb}", "ne-optimiziran", "piše SAMO PLC"));
            blocks.Add(Row(HmiDbName(k), "poljubna", "optimiziran", "vmesnik za panel / program stroja"));
            blocks.Add(Row(InstanceDbName(k), "poljubna", "optimiziran", $"instanca `{FbName}`"));
        }
        blocks.Add(Row(FbName, "poljubna", "optimiziran", "logika handshake (en FB za vse postaje)"));
        blocks.Add(Row(CycleFcName, "poljubna", "optimiziran", "klic vseh postaj – v OB1"));
        d.Table(new[] { "Blok", "Številka", "Dostop", "Opomba" }, blocks);
        d.Warning("Pri DB-jih heartbeat in `…_Write` v Watch table **nikoli** ne vklapljaj Modify – piše jih samo strojni vid. `…_Write` mora pokriti vse rezultate (4 + 4·n B); če je krajši, strojni vid zapisa ne more opraviti in povezavo neprestano vzpostavlja znova (lažni triggerji).");

        d.H(1, "3. Protokol (handshake)");
        d.Bullets(
            "**Življenjski signal:** strojni vid v heartbeat DB menja bit1 vsakih 500 ms; `FB_Vision.Alive` ugasne, če se bit ne spremeni v 2 s.",
            "**Recept:** PLC zapiše `TypeNo`/`ProgramNo` (READ @0/@1). Strojni vid naloži recept `Recipes\\<Postaja>\\T<ttt>_P<ppp>.xml` in ju vrne v `TypeNo_Ack`/`ProgramNo_Ack` (WRITE @0/@1) → `RecipeOk`. Če recepta ni: ni echa, Status.Error = 1 (Ready = 0). V načinu »Ročno« (Nastavitve postaje → Vir recepta) strojni vid vrne echo takoj.",
            "**Status (WRITE @2):** bit0 Ready (povezava, brez napake, recept naložen, kamera v redu), bit1 Error, bit2 PartBad (katerikoli rezultat izven mej ali brez meritve).",
            "**Cikel:** PLC v `Trigger` (READ @2) zapiše novo številko 1..254 → en zajem + meritev. Strojni vid zapiše Status, vse rezultate in na koncu **potrditev** `Trigger_Ack` = ista številka v WRITE @3. Ob potrditvi so Status.PartBad in rezultati že veljavni (`FB_Vision.Done` jih zaklene).",
            "**Reset:** vrednost 0 ali 255 v `Trigger` – strojni vid jo takoj vrne v `Trigger_Ack`, brez cikla.",
            "**Ni meritve:** rezultat = −1E9 in PartBad = 1.",
            $"**Časovna kontrola:** `{FbName}.ResponseTime` (privzeto 5 s) → `Timeout`.",
            "**DMC:** PLC zapiše DMC kosa v READ @6 (66 znakov, ostanek $00); strojni vid ga zapiše v tabelo rezultatov in ga lahko uporabi za ime slike.");

        d.H(1, "4. Postaje");
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            d.H(2, $"{Id(k)} – {s.DisplayName}");
            d.Table(new[] { "#", "Rezultat", "Enota", "Decimalke", "Spodnja meja", "Zgornja meja", "WRITE DB naslov" },
                s.Results.Select((r, i) => Row((i + 1).ToString(), r.Name, r.Unit, r.Decimals.ToString(), Num(r.Lower), Num(r.Upper), $"DB{s.WriteDb}.DBD{ResultOffset(i + 1)}")));
            var sig = PlcLayout.Signals(m).Where(x => x.Station == Id(k)).ToList();
            d.H(3, $"WRITE DB{s.WriteDb} `{WriteDbName(k)}` – strojni vid → PLC");
            d.Table(new[] { "Naslov", "Tip", "Član", "Pomen" }, sig.Where(x => x.Direction == ToPlc).Select(x => Row(x.Address, x.Type, x.Member, x.Meaning)));
            d.H(3, $"READ DB{s.ReadDb} `{ReadDbName(k)}` – PLC → strojni vid");
            d.Table(new[] { "Naslov", "Tip", "Član", "Pomen" }, sig.Where(x => x.Direction == FromPlc).Select(x => Row(x.Address, x.Type, x.Member, x.Meaning)));
        }

        d.H(1, "5. Vmesnik za program stroja / panel (`VISION_<Postaja>_HMI`)");
        d.Table(new[] { "Član", "Tip", "Smer", "Pomen" }, new[]
        {
            Row("Start", "Bool", "ukaz", "dvižni rob = zahteva za inšpekcijo (samo ko Ready, ni Error, RecipeOk, Alive in ni Busy)"),
            Row("ResetReq", "Bool", "ukaz", "dvižni rob = reset handshake (zahteva 0)"),
            Row("TypeSel / ProgramSel", "Byte", "ukaz", "izbrani recept (0 = ni izbire)"),
            Row("DmcText / DmcSet", "String[66] / Bool", "ukaz", "DmcSet = 1 prepiše DmcText v READ DB (PLC bit sam pobriše)"),
            Row("Ready / Error / Alive / RecipeOk", "Bool", "stanje", "stanje strojnega vida"),
            Row("Busy / Done / Timeout", "Bool", "stanje", "Done = en cikel PLC ob potrditvi"),
            Row("PartOk / PartBad", "Bool", "rezultat", "zadnji kos (zaklenjen ob Done)"),
            Row("Result[1..n]", "Array of Real", "rezultat", "zadnji rezultati (zaklenjeni ob Done)"),
            Row("ReqNo", "USInt", "stanje", "zadnja poslana številka zahteve"),
            Row("CountOk / CountNok", "DInt", "števca", "povečata se ob Done"),
        });

        d.H(1, "6. Zagon – preizkus");
        d.Steps(
            "Aurora: Nastavitve → Komunikacija – IP, Rack/Slot in številke DB se ujemajo s PLC. Diagnostika → stanje povezave »povezan«.",
            "PLC: `Alive` in `Ready` = 1, `Error` = 0.",
            "Type/Program obstoječega recepta (v načinu PLC) → `RecipeOk` = 1. Neobstoječ recept → `Error` = 1, `Start` ne deluje.",
            "`Start` → kratko `Busy`, nato `Done`; `ReqNo` +1, `Result[…]` enak vrednostim v Aurora tabeli, OK/NOK števec +1, brez lažnih ciklov.",
            "Meje rezultata v Aurori nastavi tako, da je kos NOK → `PartBad` = 1.",
            "`ResetReq` → zahteva 0, Aurora takoj vrne 0 (brez cikla).",
            "Aurora ustavi → po ~2 s `Alive` = 0.");
        return d;
    }

    public static DocBuilder HmiGuide(VisionProject m, string projectFile)
    {
        var d = new DocBuilder($"{m.Name} – navodila za HMI strojnega vida");
        d.P($"Generirano z AVG, {DateTime.Now:d. M. yyyy}. Aurora projekt: `{projectFile}`.");

        d.H(1, "1. Navigacija");
        d.Bullets(m.Stations.Select((s, i) => $"**{s.DisplayName}** – stran postaje {Id(i + 1)} ({s.Results.Count} {Plural(s.Results.Count)})")
            .Append("**Dnevnik** – dogodki in napake (izvoz v CSV)")
            .Append("**Nastavitve** – komunikacija, diagnostika, shranjevanje slik, zavihek za vsako postajo, tema in jezik"));
        d.P("Gumb postaje utripa rdeče, ko je postaja v napaki (napaka kamere / zajema).");

        d.H(1, "2. Stran postaje");
        d.Bullets(
            "Slika zadnjega zajema z izrisom meritve; status: Pripravljen, Napaka, Slab kos.",
            "**Graf** – zgodovina izbranega rezultata z mejama; rezultat izbereš v seznamu **»Rezultat v grafu:«** nad grafom. Os Y in število točk se nastavita v Nastavitvah postaje.",
            $"**Tabela** – zadnji cikli: tip, Start ID, čas cikla, slika, OK/NOK, rezultati in DMC (na zaslonu do {ResultGenerator.MaxResultsInGrid} rezultatov, izvoz vsebuje vse). Dvoklik na vrstico odpre shranjeno sliko.",
            "**Izvoz podatkov** – tabela v novo datoteko `Files\\<Postaja>_Rezultati_<datum_čas>.csv`; **Počisti** – izprazni tabelo in graf.",
            "**Proži** – ročni zajem (enako kot zahteva iz PLC); **Proizvodnja** – števca OK/NOK, Start/Stop štetja, Ponastavi.");

        d.H(1, "3. Nastavitve");
        d.Bullets(
            "**Komunikacija** – IP naslov PLC, Rack, Slot, številke DB (heartbeat, WRITE/READ za vsako postajo), prag zastoja povezave.",
            "**Diagnostika** – stanje povezave in tabela signalov v živo za vsako postajo (vrednosti, ki jih strojni vid bere iz PLC in piše v PLC).",
            "**Shranjevanje slik** – kaj shranjevati (Oboje / Samo OK / Samo NOK / Ne shranjuj), poimenovanje (Index / Timestamp / DMC), največ OK/NOK slik, največja starost; mapi OK/NOK za vsako postajo.",
            "**Zavihek postaje** – način zajema (mapa slik ali GigE kamera), rezultati (spodnja/zgornja meja, decimalke, os Y grafa), število točk v grafu, recept (vir Ročno/PLC, shrani, naloži, ustvari nov, kopiraj).",
            "**Tema** in **Jezik** (spodnji pas). Nov jezik = kopija datoteke v `Files\\Lang\\` z novim imenom.");
        d.Warning("Spremembe nastavitev se shranijo šele s klikom **Shrani nastavitve** (vse v `Files\\AppSettings.xml`, potrditev v Dnevniku). Ob zagonu se naložijo samodejno.");

        d.H(1, "4. Rezultati postaj");
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            d.H(2, $"{s.DisplayName} ({Id(k)})");
            d.Table(new[] { "#", "Rezultat", "Enota", "Spodnja meja", "Zgornja meja", "Decimalke" },
                s.Results.Select((r, i) => Row((i + 1).ToString(), r.Name, r.Unit, Num(r.Lower), Num(r.Upper), r.Decimals.ToString())));
            d.P($"Kos je NOK, če je katerikoli rezultat izven mej ali ni izmerjen. Recepti: `Recipes\\{Id(k)}\\`, slike: `SavedFiles\\{Id(k)}\\OK` in `…\\NOK`.");
        }

        d.H(1, "5. Datoteke");
        d.Table(new[] { "Pot", "Vsebina" }, new[]
        {
            Row("Files\\AppSettings.xml", "vse nastavitve"),
            Row("Files\\Lang\\*.xml", "napisi HMI (jezik)"),
            Row("Files\\Log\\", "dnevnik po dnevih + dnevnik sprememb HMI"),
            Row("Recipes\\<Postaja>\\T<ttt>_P<ppp>.xml", "recepti (Type / Program)"),
            Row("SavedFiles\\<Postaja>\\OK, NOK", "shranjene slike"),
        });
        return d;
    }

    private static string Plural(int n) => (n % 100) switch { 1 => "rezultat", 2 => "rezultata", 3 or 4 => "rezultati", _ => "rezultatov" };
    private static IReadOnlyList<string> Row(params string[] cells) => cells;
}
