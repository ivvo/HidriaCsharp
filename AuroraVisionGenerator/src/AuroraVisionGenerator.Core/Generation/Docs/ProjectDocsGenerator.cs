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
        d.Table(new[] { "Postaja", "Ime", "WRITE DB (SV → PLC)", "READ DB (PLC → SV)", "Rezultatov", "Dolžina WRITE DB", "Vmesnik za program stroja" },
            m.Stations.Select((s, i) => Row(Id(i + 1), s.DisplayName, $"DB{s.WriteDb} `{WriteDbName(i + 1)}`", $"DB{s.ReadDb} `{ReadDbName(i + 1)}`",
                s.Results.Count.ToString(), $"{WriteDbLength(s.Results.Count)} B", $"`{HmiDbName(i + 1)}`")));
        d.P("Številke DB so že nastavljene v Aurora projektu (Nastavitve → Komunikacija) in jih je treba enako nastaviti v TIA.");

        d.H(1, "2. Zgradba PLC dela");
        d.P("PLC del ima dve strani. **Protokolna stran** so DB-ji s fiksnimi odmiki, ki jih bere in piše strojni vid (Aurora). **Uporabniška stran** so DB-ji, ki jih uporabljata program stroja in panel. Med njima prevaja `FB_Vision` – za vsako postajo s svojo instanco –, vse skupaj pa vsak cikel PLC poganja `Vision_Cycle` iz OB1.");
        d.Code(string.Join("\n",
            "  program stroja / panel                      PLC (generirano)                               strojni vid (Aurora)",
            "  ----------------------    -------------------------------------------------------    --------------------",
            $"  {SystemDbName,-22}<-  {CycleFcName} (OB1): heartbeat, AllReady, AnyError    <-  {HeartbeatDbName}",
            $"  VISION_<Postaja>_HMI   <-> {FbName} (instanca FB_Vision_<Postaja>_DB)          <-> VISION_<Postaja>_Write / _Read"));
        var roles = new List<IReadOnlyList<string>>
        {
            Row($"`{HeartbeatDbName}`", "globalni DB", "strojni vid", "življenjski signal strojnega vida (bit1 menja vsakih 500 ms), Offline, napaka komunikacije"),
            Row("`VISION_<Postaja>_Write`", "globalni DB", "strojni vid", "potrditve, Status (Ready / Error / PartBad), rezultati – fiksni odmiki"),
            Row("`VISION_<Postaja>_Read`", "globalni DB", $"PLC (`{FbName}`, `{CycleFcName}`)", "TypeNo, ProgramNo, Trigger, DMC – fiksni odmiki"),
            Row($"`{SystemDbName}`", "globalni DB", $"`{CycleFcName}`", "skupni signali vseh postaj: Alive, Offline, CommError, AllReady, AnyError"),
            Row("`VISION_<Postaja>_HMI`", "globalni DB", $"ukaze program stroja / panel, stanje `{FbName}`", "ukazi (Start, recept, DMC) in stanje / rezultat postaje v obliki, primerni za program stroja"),
            Row($"`{FbName}`", "funkcijski blok (koda)", "–", "logika protokola za eno postajo: recept, sprožitev, čakanje na potrditev, časovna kontrola, zaklep rezultata. En blok za vse postaje."),
            Row("`FB_Vision_<Postaja>_DB`", "instančni DB", $"`{FbName}`", "spomin FB za to postajo: časovnik odgovora, zaznava robov Start/ResetReq, zadnja številka zahteve, izhodi. Vsaka postaja ima svojega, zato se stanja ne mešajo."),
            Row($"`{CycleFcName}`", "funkcija FC (koda)", "–", "kliče se v OB1: heartbeat → VISION_System, klic FB za vsako postajo, ob Done kopira rezultate in šteje OK/NOK, prenese DMC, izračuna AllReady / AnyError"),
        };
        d.Table(new[] { "Blok", "Vrsta", "Piše", "Namen" }, roles);
        d.P($"Primerjava s programiranjem: `{FbName}` je razred, `FB_Vision_<Postaja>_DB` je en primerek (objekt) tega razreda, `{CycleFcName}` pa metoda, ki vse primerke pokliče.");
        d.Bullets(
            $"Program stroja in panel uporabljata **samo** `VISION_<Postaja>_HMI` in `{SystemDbName}`.",
            $"V `{HeartbeatDbName}`, `…_Write` in `…_Read` program stroja ne piše – to so protokolni DB-ji (fiksni odmiki, ne-optimizirani). Mešanje pisanja povzroči lažne cikle ali izgubljene potrditve.",
            "Rezultati v `…_HMI` so zaklenjeni ob `Done` in ostanejo veljavni do naslednje potrditve; v `…_Write` se med naslednjim ciklom že spreminjajo.");

        d.H(1, "3. Uvoz v TIA Portal");
        d.Warning($"**Dva obvezna koraka, ki ju TIA ne naredi sama:** (1) DB-jem, ki jih bere strojni vid, ročno nastavi številke – heartbeat **DB{m.Plc.HeartbeatDb}**, {string.Join(", ", m.Stations.Select((s, i) => $"{Id(i + 1)} WRITE **DB{s.WriteDb}** / READ **DB{s.ReadDb}**"))}. *Generate blocks from source* jim dodeli prve proste številke. (2) FC `{CycleFcName}` pokliči v OB1. Brez (1) Aurora javlja »Connection Lost« / »Read Failed«; brez (2) READ DB ostane prazen in panel se ne spreminja.");
        d.Steps(
            $"Project tree → PLC → **External source files** → **Add new external file** → `{sclFile}`.",
            "Desni klik na datoteko → **Generate blocks from source**. Če bloki z istim imenom že obstajajo, potrdi prepis.",
            $"**OBVEZNO:** DB-jem s fiksno številko v tabeli spodaj nastavi številko (Properties → General → Number, **Manual**) – TIA jih ob generiranju oštevilči sama, ne po tabeli. Pri `{HeartbeatDbName}` ter vseh `…_Write` in `…_Read` preveri **Optimized block access = OFF** (Aurora jih bere po odmikih).",
            "Odpri `…_Write` in preveri stolpec Offset: `Result[1]` = **4.0**.",
            $"**OBVEZNO:** OB1 `Main` – v prvi network povleci FC **`{CycleFcName}`** (brez parametrov). Brez tega klica PLC stran ne teče.",
            "Compile → Software (rebuild all) → Download.");
        var blocks = new List<IReadOnlyList<string>>
        {
            Row(HeartbeatDbName, $"DB{m.Plc.HeartbeatDb}", "ne-optimiziran", "piše SAMO strojni vid"),
            Row(SystemDbName, "poljubna", "optimiziran", $"skupni signali, piše {CycleFcName}"),
        };
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            blocks.Add(Row(WriteDbName(k), $"DB{s.WriteDb}", "ne-optimiziran", "piše SAMO strojni vid"));
            blocks.Add(Row(ReadDbName(k), $"DB{s.ReadDb}", "ne-optimiziran", "piše SAMO PLC"));
            blocks.Add(Row(HmiDbName(k), "poljubna", "optimiziran", "ukazi in stanje za program stroja / panel"));
            blocks.Add(Row(InstanceDbName(k), "poljubna", "optimiziran", $"spomin `{FbName}` za {Id(k)}"));
        }
        blocks.Add(Row(FbName, "poljubna", "optimiziran", "logika protokola (en FB za vse postaje)"));
        blocks.Add(Row(CycleFcName, "poljubna", "optimiziran", "poganja vse postaje – klic v OB1"));
        d.P("Številko je treba nastaviti samo pri DB-jih, ki jih bere strojni vid; pri ostalih je vseeno, katero dodeli TIA (Aurora jih ne bere).");
        d.Table(new[] { "Blok", "Številka", "Dostop", "Opomba" }, blocks);
        d.Warning("Pri DB-jih heartbeat in `…_Write` v Watch table **nikoli** ne vklapljaj Modify – piše jih samo strojni vid. `…_Write` mora pokriti vse rezultate (4 + 4·n B); če je krajši, strojni vid zapisa ne more opraviti in povezavo neprestano vzpostavlja znova (lažni triggerji).");

        d.H(1, "4. Protokol (handshake)");
        d.Bullets(
            $"**Življenjski signal:** strojni vid v heartbeat DB menja bit1 vsakih 500 ms; `{SystemDbName}.Alive` ugasne, če se bit ne spremeni v 2 s.",
            "**Recept:** PLC zapiše `TypeNo`/`ProgramNo` (READ @0/@1). Strojni vid naloži recept `Recipes\\<Postaja>\\T<ttt>_P<ppp>.xml` in ju vrne v `TypeNo_Ack`/`ProgramNo_Ack` (WRITE @0/@1) → `RecipeOk`. Če recepta ni ali je `TypeNo` = 0 (ni izbire): ni echa, Status.Error = 1 (Ready = 0), `RecipeOk` = 0 – Start ne deluje. V načinu »Ročno« (Nastavitve postaje → Vir recepta) strojni vid vrne echo takoj.",
            "**Status (WRITE @2):** bit0 Ready (povezava, brez napake, recept naložen, kamera v redu – v načinu GigE strojni vid kamero preverja vsako sekundo brez triggerja, zato Ready ob izpadu kamere pade v nekaj sekundah in se po vrnitvi kamere sam dvigne), bit1 Error, bit2 PartBad (katerikoli rezultat izven mej ali brez meritve).",
            "**Cikel:** PLC v `Trigger` (READ @2) zapiše novo številko 1..254 → en zajem + meritev. Strojni vid zapiše Status, vse rezultate in na koncu **potrditev** `Trigger_Ack` = ista številka v WRITE @3. Ob potrditvi so Status.PartBad in rezultati že veljavni (`FB_Vision.Done` jih zaklene).",
            "**Reset:** vrednost 0 ali 255 v `Trigger` – strojni vid jo takoj vrne v `Trigger_Ack`, brez cikla.",
            "**Ni meritve:** rezultat = −1E9 in PartBad = 1.",
            $"**Časovna kontrola:** `{FbName}.ResponseTime` (privzeto 5 s) → `Timeout`.",
            "**DMC:** PLC zapiše DMC kosa v READ @6 (66 znakov, ostanek $00); strojni vid ga zapiše v tabelo rezultatov in ga lahko uporabi za ime slike.");

        d.H(1, "5. Uporaba v programu stroja");
        d.H(2, "Tipično zaporedje (ena postaja)");
        d.Steps(
            "Pred začetkom: `TypeSel`/`ProgramSel` nastavljena, počakaj `RecipeOk` (pri več postajah zadošča `VISION_System.AllReady`).",
            "Kos v položaju → postavi `Start` (dvižni rob sproži cikel; dokler je `Busy`, nov `Start` ne učinkuje).",
            "Počakaj `Done` (en cikel PLC) ali `Timeout`. Ob `Done` sta `PartOk`/`PartBad` in `Result[1..n]` veljavna in zaklenjena.",
            "Ponastavi `Start` in nadaljuj sekvenco glede na `PartOk` / `PartBad`.",
            "`AnyError` (ali `Error`/`Timeout` postaje) → alarm; po odpravi napake po potrebi `ResetReq`.");
        d.H(2, $"Skupni signali (`{SystemDbName}`)");
        d.Table(new[] { "Član", "Tip", "Pomen" }, new[]
        {
            Row("Alive", "Bool", "strojni vid teče (heartbeat bit1 se je spremenil v zadnjih 2 s)"),
            Row("Offline", "Bool", "heartbeat bit0 – strojni vid nima povezave s PLC"),
            Row("CommError", "Bool", "heartbeat bit2 – napaka komunikacije"),
            Row("AllReady", "Bool", "Alive in vse postaje Ready, RecipeOk, brez Error – en pogoj za začetek cikla stroja"),
            Row("AnyError", "Bool", "ni Alive, CommError ali katerakoli postaja Error / Timeout – en bit za skupni alarm"),
        });
        d.H(2, "Postaja (`VISION_<Postaja>_HMI`)");
        d.Table(new[] { "Član", "Tip", "Smer", "Pomen" }, new[]
        {
            Row("Start", "Bool", "ukaz", "dvižni rob = zahteva za inšpekcijo (samo ko Ready, ni Error, RecipeOk, Alive in ni Busy)"),
            Row("ResetReq", "Bool", "ukaz", "dvižni rob = reset protokola (Trigger 0)"),
            Row("TypeSel / ProgramSel", "Byte", "ukaz", "izbrani recept (0 = ni recepta: Error, Start ne deluje)"),
            Row("DmcText / DmcSet", "String[66] / Bool", "ukaz", "DmcSet = 1 prepiše DmcText v READ DB (PLC bit sam pobriše)"),
            Row("Ready / Error / RecipeOk", "Bool", "stanje", "stanje strojnega vida za to postajo"),
            Row("Alive", "Bool", "stanje", $"kopija `{SystemDbName}.Alive` (za panel postaje)"),
            Row("Busy / Done / Timeout", "Bool", "stanje", "Done = en cikel PLC ob potrditvi"),
            Row("PartOk / PartBad", "Bool", "rezultat", "zadnji kos (zaklenjen ob Done)"),
            Row("Result[1..n]", "Array of Real", "rezultat", "zadnji rezultati (zaklenjeni ob Done); pomen po postajah v poglavju 6"),
            Row("ReqNo", "USInt", "stanje", "zadnja poslana številka zahteve"),
            Row("CountOk / CountNok", "DInt", "števca", "povečata se ob Done"),
        });

        d.H(1, "6. Postaje");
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

        d.H(1, "7. Zaslon KTP700");
        d.P($"Za vsako postajo je generiran zaslon za panel KTP700 Basic (800×480, WinCC Basic/Comfort V20) v obliki TIA Openness XML za uvoz s **TIA_ToolKit**: " +
            "stanje strojnega vida (LED), izbira recepta, START/Reset, zadnji rezultati, števca OK/NOK in vnos DMC. Zaslon uporablja predlogo " +
            $"`{HmiScreenGenerator.DefaultTemplate}` (glava in noga panela).");
        d.Table(new[] { "Postaja", "Datoteka", "Ime zaslona", "Številka" },
            m.Stations.Select((s, i) => Row(Id(i + 1), $"`PLC\\{HmiScreenGenerator.RelativePath(i + 1)}`", HmiScreenGenerator.ScreenName(i + 1), HmiScreenGenerator.ScreenNumber(i + 1).ToString())));
        d.Steps(
            $"HMI → **HMI tags** → tabela tagov: povleci vanjo DB-je `{SystemDbName}` in `VISION_<Postaja>_HMI` (po uvozu PLC dela). TIA ustvari tage z imeni `<DB>_<član>`, npr. `{HmiDbName(1)}_Start`.",
            $"V predlogi `{HmiScreenGenerator.DefaultTemplate}` mora obstajati notranji tag `{HmiScreenGenerator.DefaultScreenNumberTag}` (UInt) – zaslon vanj ob odprtju zapiše svojo številko.",
            "V TIA ustvari prazne zaslone z imeni iz tabele (TIA_ToolKit uvaža samo zaslone, ki v projektu že obstajajo).",
            "TIA_ToolKit: izvozi HMI napravo, nato generirano datoteko skopiraj čez `<izvoz>\\<HMI naprava>\\Screens\\<ime zaslona>.xml`.",
            "TIA_ToolKit: uvozi zaslone (prepiše obstoječe), nato HMI → Compile.",
            "**Text and graphic lists → `TextList_ScreenNames`:** za vsak zaslon dodaj vnos Value = številka zaslona (tabela zgoraj), Text = ime za glavo (npr. »Strojni vid – " +
                $"{(m.Stations.Count > 0 ? m.Stations[0].DisplayName : "Postaja 1")}«). Spustni seznam v glavi predloge prikazuje in preklaplja zaslone po tem seznamu (`ActivateScreenByNumber`) – brez vnosa zaslona ni na izbiro. Besedilo vpiši v vseh jezikih Runtime.",
            "Download na panel: desni klik **HMI_1 → Download to device → Software (all)**; v Load preview obkljukaj **Overwrite all**, **Fit pusti neobkljukan**. Po nalaganju preveri **Info → General**: »Loading completed (errors: 0)«.");
        d.Warning("Pri nalaganju na panel **ne obkljukaj Fit**, razen če so v TIA nameščene slike panelov (HMI device images) za verzijo naprave v projektu. Sicer nalaganje propade z »Adaptation of target device failed … missing panel image« in na panelu ostane stari projekt – simulacija pa medtem deluje, zato je videti kot napaka v projektu. Če TIA brez Fit ne pusti naložiti, v Device configuration nastavi verzijo naprave HMI enako, kot je na panelu (Change device).");
        d.Bullets(
            $"HMI polja so od 0: PLC `Result[1]` je na panelu `…_Result[0]`. Kartica »Zadnji rezultat« pokaže prve {HmiScreenGenerator.MaxShownResults} rezultate.",
            $"Številke zaslonov 100 + postaja (101, 102 …) morajo biti v HMI projektu proste; ime in številko lahko po uvozu spremeniš v TIA.",
            "Prikaz na panelu je začetna vrednost tagov, dokler PLC programa (DB-jev) ne naložiš na PLC – po spremembi DB vedno naredi Download.",
            "Napaka »tag does not exist« pri prevajanju: tagi DB-jev niso povlečeni v tabelo tagov ali se ime DB razlikuje od generiranega.");

        d.H(1, "8. Zagon – preizkus");
        d.Steps(
            "Aurora: Nastavitve → Komunikacija – IP, Rack/Slot in številke DB se ujemajo s PLC. Diagnostika → stanje povezave »povezan«.",
            $"PLC: `{SystemDbName}.Alive` = 1, `Ready` postaj = 1, `Error` = 0.",
            $"Type/Program obstoječega recepta (v načinu PLC) → `RecipeOk` = 1; ko so vse postaje pripravljene, `{SystemDbName}.AllReady` = 1. Neobstoječ recept ali Type = 0 → `Error` = 1, `AnyError` = 1, `Start` ne deluje.",
            "`Start` → kratko `Busy`, nato `Done`; `ReqNo` +1, `Result[…]` enak vrednostim v Aurora tabeli, OK/NOK števec +1, brez lažnih ciklov.",
            "Meje rezultata v Aurori nastavi tako, da je kos NOK → `PartBad` = 1.",
            "`ResetReq` → Trigger 0, Aurora takoj vrne 0 (brez cikla).",
            $"Aurora ustavi → po ~2 s `{SystemDbName}.Alive` = 0 in `AnyError` = 1.");
        d.P("**Pogoste napake pri zagonu:**");
        d.Table(new[] { "Znak", "Vzrok", "Rešitev" }, new[]
        {
            Row("Aurora: »Connection Lost« / »Read Failed«, lučka PLC povezave ugaša", "DB-ji nimajo pravih številk, so optimizirani ali niso naloženi", "številke po tabeli v poglavju 3, Optimized block access = OFF, Download"),
            Row("`…_Write` se polni, `…_Read` ostane 0, panel se ne spreminja", $"`{CycleFcName}` se ne izvaja", $"klic `{CycleFcName}` v OB1, Download programa (ne samo DB-jev), PLC v RUN"),
            Row("`Start` ne naredi ničesar", "pogoji za Start niso izpolnjeni", "Ready = 1, Error = 0, RecipeOk = 1 (Type/Program obstoječega recepta), Alive = 1"),
            Row("Panel kaže začetne vrednosti", "DB-ji niso naloženi na PLC", "Download DB-jev (ne samo Start vrednosti)"),
            Row("Zaslona strojnega vida ni v spustnem seznamu v glavi panela", "manjka vnos v `TextList_ScreenNames` ali na panelu teče stari projekt", "vnos s številko zaslona (poglavje 7); Info → General: zadnje nalaganje mora biti »Loading completed«"),
            Row("Nalaganje na panel: »Adaptation of target device failed … missing panel image«", "obkljukan Fit, slike panela za to verzijo niso nameščene v TIA", "naloži samo z Overwrite all (brez Fit) ali uskladi verzijo naprave s panelom"),
        });
        return d;
    }

    /// <summary>Preprost dokument za PLC programerja: samo kratek uvod in tabela vseh signalov od heartbeat DB naprej.</summary>
    public static DocBuilder PlcSignalsSheet(VisionProject m)
    {
        var d = new DocBuilder($"{m.Name} – signali strojni vid ↔ PLC");
        d.P($"PLC {m.Plc.Ip} (Rack {m.Plc.Rack}, Slot {m.Plc.Slot}). Strojni vid (SV) piše heartbeat DB in WRITE DB-je, PLC piše READ DB-je; vsi so **ne-optimizirani** (Optimized block access = OFF). " +
            "Cikel: PLC zapiše novo številko v `Trigger` → strojni vid zapiše `Status` in rezultate, na koncu `Trigger_Ack` = `Trigger`.");
        var rows = PlcLayout.Signals(m).Select((s, i) => (s, i)).OrderBy(x => x.s.Db).ThenBy(x => x.i).Select(x =>
        {
            var (name, text) = PlcLayout.Short(x.s);
            return Row(x.s.Address, name, x.s.Type, x.s.Direction, x.s.Station == "—" ? "vse" : x.s.StationName, text);
        });
        d.Table(new[] { "Naslov", "Signal", "Tip", "Smer", "Postaja", "Opis" }, rows);
        return d;
    }

    /// <summary>Navodila za programerja strojnega vida: kje je meritev (StationKMeasure) in izris (StationKDraw) za vsako postajo.</summary>
    public static DocBuilder VisionGuide(VisionProject m, string projectFile)
    {
        var d = new DocBuilder($"{m.Name} – navodila za programiranje strojnega vida");
        d.P($"Generirano z AVG, {DateTime.Now:d. M. yyyy}. Aurora projekt: `{projectFile}`. Posnetki zaslona in podrobnosti filtrov: dokument `VISION_HMI_GUIDE` (predloga HidriaVisionTemplate).");

        d.H(1, "1. Kje se dela");
        d.P("Vsaka postaja ima isto verigo makrofiltrov; programer strojnega vida ureja **samo dva**: meritev in izris. Vse ostalo (zajem, OK/NOK, PLC, tabela, graf, shranjevanje slik) je pripravljeno in se ne spreminja.");
        var single = m.Threading == StationThreading.SingleThread;
        d.Code((single ? "StationsTask (ena nit) → Station1MainLoop … StationNMainLoop po vrsti; StationKMainLoop\n             " : "StationKTask → StationKMainLoop")
               + " (čaka trigger; brez triggerja preverja kamero: StationKCameraCheck)\n" +
               "             → StationKCycle → StationKAcquire (zajem)\n" +
               "                             → StationKMeasure   ← MERITEV (vision program)\n" +
               "                             → StationKDraw      ← IZRIS na sliko\n" +
               "                             → StationKProcessResult (OK/NOK, PLC, shranjevanje) → StationKUpdateTable");
        d.P(single
            ? $"**Niti: ena nit (SingleThread).** Vse postaje tečejo v eni niti `StationsTask` po vrsti; vsaka čaka trigger največ {AvcodeGenerator.SingleThreadTriggerWaitMs} ms. Cikel ene postaje zadrži ostale (trigger druge postaje počaka do konca cikla). Primerno za počasnejše takte, šibkejši PC ali kamere na skupni GigE povezavi (zajemi si ne delijo pasovne širine)."
            : "**Niti: vsaka postaja svoja nit (MultiThread).** Postaje tečejo neodvisno in hkrati; cikel ene ne zadrži drugih.");
        d.Table(new[] { "Postaja", "Ime", "Meritev (vision program)", "Izris", "Prej (stara imena)" },
            m.Stations.Select((s, i) => Row(Id(i + 1), s.DisplayName, $"`{Id(i + 1)}Measure`", $"`{Id(i + 1)}Draw`", $"{Id(i + 1)}_HMI_ImageProcessing / {Id(i + 1)}_HMI_Drawing")));
        d.P("V Aurori: Project Explorer → dvoklik na makrofilter (npr. `Station1Measure`).");

        d.H(1, "2. Meritev – `StationKMeasure`");
        d.Bullets(
            "**Vhod:** `inImage` – zajeta slika (iz kamere ali mape slik, odvisno od Nastavitve postaje → Način zajema).",
            "**Rezultati:** `outDistance` = rezultat 1, `outResult2` … `outResultN` = rezultati 2..N. Tip `Real?` – če meritve ni (Nil), je kos NOK, v PLC gre −1E9.",
            "**Za izris:** `outImage` (slika naprej), `outConnectingSegment` (en `Segment2D`), `outArray` (`Segment2DArray`) – gredo v `StationKDraw`.",
            "Imen in tipov izhodov **ne spreminjaj** – nanje so vezani OK/NOK, PLC, tabela in graf. Algoritem znotraj je poljuben.",
            "Primer v predlogi: `FitSegmentToEdges` (robna črta) → merilna črta iz `StationKMeasureLineY` (nastavitev) → `SegmentToSegmentDistance` (rezultat 1); `SegmentOrientation` (kot, rezultat 2). Pri generiranih postajah so rezultati ≥ 2 kopija tega primera – **zamenjaj jih z lastnim algoritmom**.",
            "Kartica »Zadnji rezultat« na strani postaje (ena vrstica na rezultat, zelena/rdeča po mejah, »---« = ni meritve) se izračuna v `StationKHmiUpdate` iz globalov `StationKResult<k>` – v `StationKMeasure` zanjo ni treba ničesar dodati.");

        d.H(1, "3. Izris – `StationKDraw`");
        d.Bullets(
            "**Vhodi:** `inImage` (iz `StationKMeasure.outImage`), `inSegments`, `inSegments2` (geometrija iz meritve).",
            "**Izhod:** `outImageStationK` – slika z oznakami, ki jo kaže VideoBox na strani postaje. V `SavedFiles\\StationK\\OK|NOK` se shrani **izvirna** zajeta slika (brez oznak), da jo lahko kasneje znova obdelaš.",
            "Risalni filtri (Toolbox → Image Drawing): `DrawSegments_SingleColor`, `DrawCircles_SingleColor`, `DrawPoints…`, `DrawStrings…`; barva `Pixel(X=R, Y=G, Z=B)`.",
            "Za izris česa novega: v `StationKMeasure` dodaj izhod (npr. `Circle2DArray? outCircles`), v `StationKDraw` vhod, in ju poveži v `StationKCycle`.");

        d.H(1, "4. Rezultati po postajah");
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            d.H(2, $"{Id(k)} – {s.DisplayName}");
            d.Table(new[] { "#", "Izhod v `" + Id(k) + "Measure`", "Rezultat", "Enota", "Meje", "PLC" },
                s.Results.Select((r, i) => Row((i + 1).ToString(), i == 0 ? "`outDistance`" : $"`outResult{i + 1}`", r.Name, r.Unit,
                    $"{Num(r.Lower)} … {Num(r.Upper)}", $"DB{s.WriteDb}.DBD{ResultOffset(i + 1)}")));
        }

        d.H(1, "5. Parametri in recepti");
        d.Bullets(
            "Nastavljiv parameter algoritma = global (npr. `Station1MeasureLineY`, kartica Meritev in graf), ki ga uporabiš kot vhod filtra **neposredno po imenu** (ne v pod-port koordinati – tam ga zgradi z `expression`). Shrani se v `Files\\AppSettings.xml` – nov parameter dodaj v `StationKSettingsSave` / `StationKSettingsLoad`.",
            "Recept (`Recipes\\StationK\\T<ttt>_P<ppp>.xml`) vsebuje spodnjo in zgornjo mejo vsakega rezultata. Parameter, ki je odvisen od tipa/programa, dodaj v `StationKRecipeWrite` (shranjevanje) in `StationKRecipeApply` (nalaganje).",
            "Meje, decimalke in os grafa se ne programirajo – nastavijo se v Nastavitve → zavihek postaje; meje se shranijo v recept (»Shrani recept«), ostalo s »Shrani nastavitve«.");

        d.H(1, "6. Preizkus");
        d.Steps(
            "Nastavitve → zavihek postaje: Način zajema = mapa slik, izberi mapo s testnimi slikami; Shrani nastavitve.",
            "Stran postaje → **Proži**: ena slika, meritev in izris; rezultat v tabeli, OK/NOK, točka v grafu.",
            "Program Issues mora biti prazen; pri spremembah algoritma preveri, da so vsi izhodi `StationKMeasure` še povezani.",
            "Za kamero: Način zajema = GigE kamera, naslov kamere v Nastavitvah.");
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
            "**Zadnji rezultat** – vrstica na rezultat, zelena = v mejah, rdeča = izven mej, »---« = ni meritve; **Proizvodnja** – števca OK/NOK, Start/Stop štetja, Ponastavi.",
            "**Servis** (le v servisnem načinu, glej Nastavitve) – **Proži** (ročni zajem, enako kot zahteva iz PLC), **Osvetlitev [µs]** in **Ojačanje** kamere (0 / −1 = vrednost iz kamere; velja od naslednjega zajema, shrani s »Shrani nastavitve«).");

        d.H(1, "3. Nastavitve");
        d.P("Nastavitve so zaščitene z geslom (Aurora `PasswordPanel`): namesto vsebine je prijavno okno. Uporabniki in gesla so v `Files\\Servis.avuser` (ustvari/uredi v Aurora Vision Studiu: **Tools → Edit HMI User Credentials File…**; datoteko kopiraj skupaj s projektom). Odjava: gumb **Odjava** ali samodejno po 10 min nedejavnosti.");
        d.Bullets(
            "**Komunikacija** – IP naslov PLC, Rack, Slot, številke DB (heartbeat, WRITE/READ za vsako postajo).",
            "**Diagnostika** – stanje povezave in tabela signalov v živo za vsako postajo (vrednosti, ki jih strojni vid bere iz PLC in piše v PLC).",
            "**Diagnostika – Kamera** (desno od tabele signalov, za vsako postajo) – stanje zajema (OK / NAPAKA ZAJEMA / še ni zajema / slike iz mape), število zajetih slik in napak od zagona, sekunde od zadnjega uspešnega zajema, čas zajema (ms), ločljivost slike, čas zadnje napake (UTC) in nasvet, kaj preveriti. V drugem stolpcu podatki iz kamere (način GigE): model, serijska številka, firmware – prebrani ob vsaki povezavi kamere – ter temperatura (°C) in osvetlitev, kot jo ima kamera, osveženi vsakih ~30 s brez triggerja. »-« = ime parametra je prazno (ne beri) ali kamera ni povezana. Imena serijske številke, firmware in temperature so v Nastavitvah postaje (kartica Zajem, privzeto Basler ace GigE: DeviceID, DeviceFirmwareVersion, TemperatureAbs); napačno ime povzroči napako kamere (Ready 0) – v oknu Console piše »Device is not supporting parameter …«, ime popravi ali izprazni. Besedilo same napake je v oknu Console Aurore (Aurora ga programu ne posreduje).",
            "**Shranjevanje slik** – kaj shranjevati (Oboje / Samo OK / Samo NOK / Ne shranjuj), poimenovanje (Index / Timestamp / DMC), največ OK/NOK slik, največja starost; mapi OK/NOK za vsako postajo.",
            "**Zavihek postaje** – način zajema (mapa slik ali GigE kamera s programskim proženjem: strojni vid kamero ob prvem zajemu sam nastavi na Trigger Mode = On / Software in ob vsakem ciklu pošlje TriggerSoftware; kamere ne odpiraj hkrati v pylon Viewerju; luč prek izhoda kamere: polje Izhod kamere za luč (Basler ace GigE `UserOutput1`, prazno = luči ne krmili) in Zakasnitev luči v ms – luč se prižge pred proženjem in ugasne po zajemu, izhod v kameri v pylon Viewerju poveži z UserOutput1 (LineSelector Line2, LineSource UserOutput1) in shrani v privzeti UserSet1); kartica Meritev in graf (spodnja/zgornja meja, decimalke in os Y grafa vsakega rezultata, število točk v grafu, merilna črta Y); recept (vir Ročno/PLC, shrani, naloži, ustvari nov, kopiraj). Na kartici Zajem tudi imeni parametrov kamere za osvetlitev in ojačanje ter tip ojačanja (Basler ace GigE: `ExposureTimeAbs`, `GainRaw`, Integer; kamere SFNC: `ExposureTime`, `Gain`, Real).",
            "**Servisni način** (spodnji pas) – na strani vsake postaje prikaže panel Servis (Proži, osvetlitev, ojačanje), dokler so Nastavitve odklenjene; ob odjavi ali samodejnem zaklepu se panel skrije. Ne shrani se (ob zagonu izklopljen).",
            "**Tema** in **Jezik** (spodnji pas). Nov jezik = kopija datoteke v `Files\\Lang\\` z novim imenom.");
        d.Warning("Spremembe nastavitev se shranijo šele s klikom **Shrani nastavitve** (vse v `Files\\AppSettings.xml`, potrditev v Dnevniku). Ob zagonu se naložijo samodejno. **Meje rezultatov so v receptu:** po spremembi meja klikni **Shrani recept** (zapiše v aktivni recept); ob zagonu se naloži nazadnje izbrani recept (način Ročno) oz. recept, ki ga zahteva PLC.");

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
            Row("Files\\Servis.avuser", "uporabniki in gesla za Nastavitve"),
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
