using System.Text;
using AuroraVisionGenerator.Core.Model;
using static AuroraVisionGenerator.Core.Generation.Plc.PlcLayout;

namespace AuroraVisionGenerator.Core.Generation.Plc;

/// <summary>
/// SCL vir za uvoz v TIA (External source files → Generate blocks from source). Posplošitev PLC dela, preizkušenega
/// 30. 11. 2026 na S7-1215C (Tia_AuroraVision\Uvoz\AuroraVision_PLC.scl), na N postaj:
/// en FB_Vision (DB-jev postaje ne bere sam – dobi jih prek parametrov), instanca na postajo, Vision_Cycle kliče vse.
/// Komentarji so samo ASCII (varen uvoz ne glede na kodiranje).
/// </summary>
public static class PlcSclGenerator
{
    public static string Generate(VisionProject m)
    {
        var sb = new StringBuilder();
        void L(string line = "") => sb.Append(line).Append("\r\n");
        void Rule(string title) { L("// ---------------------------------------------------------------------"); L("// " + title); L("// ---------------------------------------------------------------------"); }

        L("// =====================================================================");
        L($"// {Ascii(m.Name)} - PLC stran za strojni vid (Aurora Vision)");
        L("// Generirano z AVG (Aurora Vision Generator). Postavitev: PREDLOG_PLC_STRUKTURA.md / AVG_SPEC 3.2.");
        L($"// PLC {m.Plc.Ip}, Rack {m.Plc.Rack}, Slot {m.Plc.Slot}");
        L($"//   DB{m.Plc.HeartbeatDb,-4} \"{HeartbeatDbName}\" - heartbeat (pise strojni vid)");
        L($"//   \"{SystemDbName}\" - skupni signali (Alive, AllReady, AnyError ...), pise {CycleFcName}");
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            L($"//   DB{s.WriteDb,-4} \"{WriteDbName(k)}\" - {Id(k)} ({Ascii(s.DisplayName)}): strojni vid -> PLC, {WriteDbLength(s.Results.Count)} B");
            L($"//   DB{s.ReadDb,-4} \"{ReadDbName(k)}\" - {Id(k)}: PLC -> strojni vid, {ReadDbLength} B");
        }
        L("// Uvoz: External source files -> Add new external file -> ta datoteka -> desni klik ->");
        L("//       Generate blocks from source.");
        L("// !!! OBVEZNO 1: TIA DB-jem dodeli PRVE PROSTE stevilke, ne zgornjih. Heartbeat, Write in Read DB-jem");
        L("// !!!            stevilko nastavi rocno (Properties -> General -> Number, Manual) kot zgoraj in preveri");
        L("// !!!            Optimized block access = OFF. Sicer Aurora javlja Connection Lost / Read Failed.");
        L($"// !!! OBVEZNO 2: V OB1 \"Main\" poklici FC \"{CycleFcName}\" (en klic, brez parametrov). Sicer Read DB");
        L("// !!!            ostane prazen in HMI se ne spreminja. Nato Compile (rebuild all) in Download.");
        L("// =====================================================================");
        L();

        // ---- heartbeat ----
        Rule($"DB{m.Plc.HeartbeatDb}: heartbeat (pise SAMO strojni vid): bit0 Offline, bit1 Live (500 ms), bit2 Error");
        L($"DATA_BLOCK \"{HeartbeatDbName}\"");
        L("{ S7_Optimized_Access := 'FALSE' }");
        L("VERSION : 0.1");
        L("NON_RETAIN");
        L("   STRUCT");
        L("      Heartbeat : Byte;   // 0.0 bit0 Offline, bit1 Live (menja vsakih 500 ms), bit2 Error");
        L("   END_STRUCT;");
        L();
        L("BEGIN");
        L();
        L("END_DATA_BLOCK");
        L();

        // ---- sistemski (skupni) signali ----
        Rule($"Skupni signali strojnega vida (vse postaje); pise {CycleFcName}. Optimiziran; strojni vid ga ne bere.");
        L($"DATA_BLOCK \"{SystemDbName}\"");
        L("{ S7_Optimized_Access := 'TRUE' }");
        L("VERSION : 0.1");
        L("NON_RETAIN");
        L("   STRUCT");
        L("      Alive : Bool;          // strojni vid tece: heartbeat bit1 se je spremenil v zadnjih 2 s");
        L("      Offline : Bool;        // heartbeat bit0: strojni vid nima povezave s PLC");
        L("      CommError : Bool;      // heartbeat bit2: napaka komunikacije");
        L("      AllReady : Bool;       // Alive in vse postaje Ready, RecipeOk, brez Error");
        L("      AnyError : Bool;       // ni Alive, CommError ali katerakoli postaja Error / Timeout");
        L("      LiveOld : Bool;        // interno: prejsnje stanje heartbeat bit1");
        L("      tLive : TON_TIME;      // interno: nadzor heartbeat bit1");
        L("   END_STRUCT;");
        L();
        L("BEGIN");
        L();
        L("END_DATA_BLOCK");
        L();

        // ---- DB-ji postaj ----
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            var n = s.Results.Count;
            Rule($"DB{s.WriteDb}: {Id(k)} ({Ascii(s.DisplayName)}) strojni vid -> PLC (pise SAMO strojni vid), {WriteDbLength(n)} B");
            L("// Result[k] = rezultat k na 4 + 4*(k-1) (Real, -1E9 = ni meritve):");
            for (var r = 1; r <= n; r++) L($"//   Result[{r}] @{ResultOffset(r)}: {Ascii(ResultMeaning(s.Results[r - 1]))}");
            L($"// POZOR: DB mora pokriti vse rezultate ({WriteDbLength(n)} B), sicer strojni vid zapisa ne more opraviti in");
            L("// povezavo neprestano vzpostavlja znova (lazni triggerji).");
            L($"DATA_BLOCK \"{WriteDbName(k)}\"");
            L("{ S7_Optimized_Access := 'FALSE' }");
            L("VERSION : 0.1");
            L("NON_RETAIN");
            L("   STRUCT");
            L("      TypeNo_Ack : Byte;              // 0.0  echo Type (recept nalozen)");
            L("      ProgramNo_Ack : Byte;           // 1.0  echo Program");
            L("      Status : Byte;                  // 2.0  bit0 Ready, bit1 Error, bit2 PartBad");
            L("      Trigger_Ack : Byte;             // 3.0  ack = echo Trigger (zapisan zadnji)");
            L($"      Result : Array[1..{n}] of Real;   // 4.0  rezultati 1..{n}");
            L("   END_STRUCT;");
            L();
            L("BEGIN");
            L();
            L("END_DATA_BLOCK");
            L();

            Rule($"DB{s.ReadDb}: {Id(k)} PLC -> strojni vid (pise SAMO PLC), {ReadDbLength} B");
            L($"DATA_BLOCK \"{ReadDbName(k)}\"");
            L("{ S7_Optimized_Access := 'FALSE' }");
            L("VERSION : 0.1");
            L("NON_RETAIN");
            L("   STRUCT");
            L("      TypeNo : Byte;                  // 0.0  tip (recept), 0 = brez izbire");
            L("      ProgramNo : Byte;               // 1.0  program (recept)");
            L("      Trigger : Byte;                 // 2.0  nova stevilka 1..254 = en cikel; 0/255 = reset");
            L("      Reserve_3 : Byte;               // 3.0");
            L("      Reserve_4 : Byte;               // 4.0");
            L("      Reserve_5 : Byte;               // 5.0");
            L($"      DMC : Array[0..{DmcLength - 1}] of Char;     // {DmcOffset}.0  DMC / serijska stevilka (ostanek $00)");
            L("   END_STRUCT;");
            L();
            L("BEGIN");
            L();
            L("END_DATA_BLOCK");
            L();

            Rule($"{Id(k)}: vmesnik za HMI panel / program stroja (optimiziran; strojni vid ga ne bere)");
            L($"DATA_BLOCK \"{HmiDbName(k)}\"");
            L("{ S7_Optimized_Access := 'TRUE' }");
            L("VERSION : 0.1");
            L("NON_RETAIN");
            L("   STRUCT");
            L("      // ukazi");
            L("      Start : Bool;          // zahteva za inspekcijo (dvizni rob)");
            L("      ResetReq : Bool;       // reset handshake -> Trigger = 0");
            L("      TypeSel : Byte;        // izbrani tip (0 = ni recepta -> Error)");
            L("      ProgramSel : Byte;     // izbrani program");
            L($"      DmcText : String[{DmcLength}];  // DMC za strojni vid");
            L("      DmcSet : Bool;         // prenesi DmcText v READ DB (PLC ga pobrise)");
            L($"      // stanje (pise {FbName})");
            L("      Ready : Bool;          // strojni vid pripravljen");
            L("      Error : Bool;          // napaka strojnega vida");
            L("      Alive : Bool;          // live bit se spreminja (strojni vid tece)");
            L("      RecipeOk : Bool;       // Type/Program potrjen (echo)");
            L("      Busy : Bool;           // inspekcija tece");
            L("      Done : Bool;           // inspekcija koncana (en cikel PLC)");
            L("      Timeout : Bool;        // ni odgovora v casu ResponseTime");
            L("      PartBad : Bool;        // zadnji kos NOK (zaklenjen ob Done)");
            L("      PartOk : Bool;         // zadnji kos OK (zaklenjen ob Done)");
            // HMI DB: najmanj 2 elementa. TIA iz Array[1..1] ob vleku DB-ja v HMI tabelo tagov ne naredi polja
            // (tag ..._Result{} tipa Real, potrjeno 11. 12. 2026), zato zaslonov ..._Result[0] ne najde.
            // Z 2 elementoma je tag polje kot pri ostalih postajah; FB_Vision kopira le 1..n.
            L(n >= 2
                ? $"      Result : Array[1..{n}] of Real;   // zadnji rezultati (zaklenjeni ob Done)"
                : "      Result : Array[1..2] of Real;   // zadnji rezultat = Result[1] (Result[2] neuporabljen: TIA iz Array[1..1] ne naredi HMI polja)");
            L("      ReqNo : USInt;         // zadnja poslana stevilka zahteve");
            L("      CountOk : DInt;        // stevec OK");
            L("      CountNok : DInt;       // stevec NOK");
            L("   END_STRUCT;");
            L();
            L("BEGIN");
            L();
            L("END_DATA_BLOCK");
            L();
        }

        // ---- FB ----
        Rule($"{FbName}: Type/Program, status, zivljenjski signal, trigger + potrditev (en FB za vse postaje)");
        L($"FUNCTION_BLOCK \"{FbName}\"");
        L("{ S7_Optimized_Access := 'TRUE' }");
        L("VERSION : 0.1");
        L("   VAR_INPUT");
        L("      Start : Bool;              // zahteva za inspekcijo (dvizni rob)");
        L("      ResetReq : Bool;           // reset handshake (Trigger = 0)");
        L("      TypeSel : Byte;            // izbrani tip (0 = ni recepta -> Error)");
        L("      ProgramSel : Byte;         // izbrani program");
        L($"      Alive : Bool;              // {SystemDbName}.Alive (strojni vid tece)");
        L("      TypeNoAck : Byte;          // WRITE DB @0");
        L("      ProgramNoAck : Byte;       // WRITE DB @1");
        L("      Status : Byte;             // WRITE DB @2");
        L("      TriggerAck : Byte;         // WRITE DB @3 (ack)");
        L("      ResponseTime : Time := T#5S;   // najdaljsi cas odgovora");
        L("   END_VAR");
        L("   VAR_OUTPUT");
        L("      TypeNo : Byte;             // -> READ DB @0");
        L("      ProgramNo : Byte;          // -> READ DB @1");
        L("      Trigger : Byte;            // -> READ DB @2");
        L("      Ready : Bool;");
        L("      Error : Bool;");
        L("      RecipeOk : Bool;");
        L("      Busy : Bool;");
        L("      Done : Bool;               // en cikel PLC ob potrditvi");
        L("      Timeout : Bool;");
        L("      PartBad : Bool;            // veljaven ob Done (zaklenjen)");
        L("      PartOk : Bool;             // veljaven ob Done (zaklenjen)");
        L("      ReqNo : USInt;");
        L("   END_VAR");
        L("   VAR");
        L("      tResp : TON_TIME;");
        L("      rStart : R_TRIG;");
        L("      rReset : R_TRIG;");
        L("   END_VAR");
        L();
        L("BEGIN");
        L("   // 1) Type / Program -> strojni vid; potrditev = echo");
        L("   #TypeNo := #TypeSel;");
        L("   #ProgramNo := #ProgramSel;");
        L("   #RecipeOk := (#TypeNoAck = #TypeSel) AND (#ProgramNoAck = #ProgramSel);");
        L();
        L("   // 2) Status strojnega vida");
        L("   #Ready := #Status.%X0;");
        L("   #Error := #Status.%X1;");
        L();
        L($"   // 3) Zivljenjski signal: vhod Alive ({SystemDbName}.Alive, en nadzor za vse postaje v {CycleFcName})");
        L();
        L("   // 4) Reset handshake (0 = reset; strojni vid takoj vrne echo 0)");
        L("   #rReset(CLK := #ResetReq);");
        L("   IF #rReset.Q THEN");
        L("      #Trigger := 16#00;");
        L("      #Busy := FALSE;");
        L("      #Timeout := FALSE;");
        L("   END_IF;");
        L();
        L("   // 5) Trigger: nova stevilka 1..254 (0 in 255 sta reset)");
        L("   #Done := FALSE;");
        L("   #rStart(CLK := #Start);");
        L("   IF #rStart.Q AND NOT #Busy AND #Ready AND NOT #Error AND #RecipeOk AND #Alive THEN");
        L("      IF #ReqNo >= 254 THEN");
        L("         #ReqNo := 1;");
        L("      ELSE");
        L("         #ReqNo := #ReqNo + 1;");
        L("      END_IF;");
        L("      #Trigger := USINT_TO_BYTE(#ReqNo);");
        L("      #Busy := TRUE;");
        L("      #Timeout := FALSE;");
        L("   END_IF;");
        L();
        L("   // 6) Odgovor: Trigger_Ack == Trigger. Status in rezultati so ob ack-u ze veljavni");
        L("   //    (strojni vid jih zapise pred ack-om) -> zaklenemo PartBad/PartOk (rezultate kopira Vision_Cycle).");
        L("   #tResp(IN := #Busy, PT := #ResponseTime);");
        L("   IF #Busy AND (#TriggerAck = USINT_TO_BYTE(#ReqNo)) THEN");
        L("      #Busy := FALSE;");
        L("      #Done := TRUE;");
        L("      #PartBad := #Status.%X2;");
        L("      #PartOk := NOT #Status.%X2;");
        L("   ELSIF #tResp.Q THEN");
        L("      #Busy := FALSE;");
        L("      #Timeout := TRUE;");
        L("   END_IF;");
        L("END_FUNCTION_BLOCK");
        L();

        for (var k = 1; k <= m.Stations.Count; k++)
        {
            L($"DATA_BLOCK \"{InstanceDbName(k)}\"");
            L("{ S7_Optimized_Access := 'TRUE' }");
            L("VERSION : 0.1");
            L("NON_RETAIN");
            L($"\"{FbName}\"");
            L();
            L("BEGIN");
            L();
            L("END_DATA_BLOCK");
            L();
        }

        // ---- FC ----
        Rule($"{CycleFcName}: klici {FbName} za vse postaje, zaklep rezultatov, stevca, DMC. Poklici v OB1 \"Main\".");
        L($"FUNCTION \"{CycleFcName}\" : Void");
        L("{ S7_Optimized_Access := 'TRUE' }");
        L("VERSION : 0.1");
        L("   VAR_TEMP");
        L("      i : Int;");
        L("      cnt : UInt;");
        L("   END_VAR");
        L();
        L("BEGIN");
        var sys = $"\"{SystemDbName}\"";
        var hb = $"\"{HeartbeatDbName}\".Heartbeat";
        L("   // ===== skupno: heartbeat strojnega vida (en nadzor za vse postaje) =====");
        L($"   {sys}.tLive(IN := ({hb}.%X1 = {sys}.LiveOld), PT := T#2S);");
        L($"   {sys}.LiveOld := {hb}.%X1;");
        L($"   {sys}.Alive := NOT {sys}.tLive.Q;");
        L($"   {sys}.Offline := {hb}.%X0;");
        L($"   {sys}.CommError := {hb}.%X2;");
        L();
        for (var k = 1; k <= m.Stations.Count; k++)
        {
            var s = m.Stations[k - 1];
            var hmi = $"\"{HmiDbName(k)}\"";
            var wr = $"\"{WriteDbName(k)}\"";
            var rd = $"\"{ReadDbName(k)}\"";
            L($"   // ===== {Id(k)} ({Ascii(s.DisplayName)}): WRITE DB{s.WriteDb}, READ DB{s.ReadDb}, {s.Results.Count} rezultatov =====");
            L($"   \"{InstanceDbName(k)}\"(Start := {hmi}.Start,");
            var pad = new string(' ', InstanceDbName(k).Length + 6);
            foreach (var line in new[]
            {
                $"ResetReq := {hmi}.ResetReq,",
                $"TypeSel := {hmi}.TypeSel,",
                $"ProgramSel := {hmi}.ProgramSel,",
                $"Alive := {sys}.Alive,",
                $"TypeNoAck := {wr}.TypeNo_Ack,",
                $"ProgramNoAck := {wr}.ProgramNo_Ack,",
                $"Status := {wr}.Status,",
                $"TriggerAck := {wr}.Trigger_Ack,",
                $"TypeNo => {rd}.TypeNo,",
                $"ProgramNo => {rd}.ProgramNo,",
                $"Trigger => {rd}.Trigger,",
                $"Ready => {hmi}.Ready,",
                $"Error => {hmi}.Error,",
                $"RecipeOk => {hmi}.RecipeOk,",
                $"Busy => {hmi}.Busy,",
                $"Done => {hmi}.Done,",
                $"Timeout => {hmi}.Timeout,",
                $"PartBad => {hmi}.PartBad,",
                $"PartOk => {hmi}.PartOk,",
                $"ReqNo => {hmi}.ReqNo);",
            }) L(pad + line);
            L($"   {hmi}.Alive := {sys}.Alive;");
            L();
            L("   // ob potrditvi: rezultati + stevca OK / NOK");
            L($"   IF {hmi}.Done THEN");
            // element za elementom: TIA ne dovoli dodelitve celega polja med neoptimiziranim (_Write) in optimiziranim (_HMI) DB ("Invalid assignment")
            L($"      FOR #i := 1 TO {s.Results.Count} DO");
            L($"         {hmi}.Result[#i] := {wr}.Result[#i];");
            L("      END_FOR;");
            L($"      IF {hmi}.PartBad THEN");
            L($"         {hmi}.CountNok := {hmi}.CountNok + 1;");
            L("      ELSE");
            L($"         {hmi}.CountOk := {hmi}.CountOk + 1;");
            L("      END_IF;");
            L("   END_IF;");
            L();
            L($"   // DMC -> READ DB (Array[0..{DmcLength - 1}] of Char, ostanek = $00)");
            L($"   IF {hmi}.DmcSet THEN");
            L($"      FOR #i := 0 TO {DmcLength - 1} DO");
            L($"         {rd}.DMC[#i] := '$00';");
            L("      END_FOR;");
            L($"      Strg_TO_Chars(Strg := {hmi}.DmcText,");
            L("                    pChars := 0,");
            L("                    Cnt => #cnt,");
            L($"                    Chars := {rd}.DMC);");
            L($"      {hmi}.DmcSet := FALSE;");
            L("   END_IF;");
            L();
        }
        var ids = Enumerable.Range(1, m.Stations.Count).Select(k => $"\"{HmiDbName(k)}\"").ToList();
        L("   // ===== skupno: pripravljenost / napaka vseh postaj =====");
        L($"   {sys}.AllReady := {sys}.Alive");
        foreach (var h in ids) L($"      AND {h}.Ready AND {h}.RecipeOk AND NOT {h}.Error");
        L("      ;");
        L($"   {sys}.AnyError := NOT {sys}.Alive OR {sys}.CommError");
        foreach (var h in ids) L($"      OR {h}.Error OR {h}.Timeout");
        L("      ;");
        L("END_FUNCTION");
        L();
        return sb.ToString();
    }
}
