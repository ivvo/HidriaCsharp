using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Avhmi;
using AuroraVisionGenerator.Core.Generation;
using AuroraVisionGenerator.Core.Model;
using AuroraVisionGenerator.Core.Validation;
using Xunit.Abstractions;

namespace AuroraVisionGenerator.Tests;

public class GeneratorTests
{
    private readonly ITestOutputHelper _out;
    public GeneratorTests(ITestOutputHelper output) { _out = output; }

    /// <summary>Model, ki ustreza predlogi (1 postaja, razdalja + kot, privzeti PLC).</summary>
    public static VisionProject TemplateModel(int stations = 1)
    {
        var p = new VisionProject();
        for (var i = 0; i < stations; i++)
        {
            var s = p.CreateStation();
            s.Results.Clear();
            s.Results.Add(new ResultModel { Name = "Razdalja", Unit = "mm", Decimals = 3, Lower = 0, Upper = 300 });
            s.Results.Add(new ResultModel { Name = "Kot", Unit = "°", Decimals = 2, Lower = 0, Upper = 180 });
            p.Stations.Add(s);
        }
        return p;
    }

    private static string NewOutputDir(string name)
    {
        var d = Path.Combine(Path.GetTempPath(), "AVG_tests", Guid.NewGuid().ToString("N")[..8], name);
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void OneStation_TemplateModel_ReproducesTemplate()
    {
        var outDir = NewOutputDir("Golden");
        var r = ProjectGenerator.Generate(TemplateModel(), outDir, TemplatePaths.Dir);
        Assert.False(r.HasErrors, string.Join("\n", r.Issues));
        Assert.Equal(File.ReadAllBytes(TemplatePaths.Avcode), File.ReadAllBytes(Path.Combine(outDir, "Golden.avcode")));
        Assert.Equal(File.ReadAllBytes(TemplatePaths.Avhmi), File.ReadAllBytes(Path.Combine(outDir, "Golden.avhmi")));
        Assert.Contains("Path=\"Golden.avcode\"", File.ReadAllText(Path.Combine(outDir, "Golden.avproj")));
    }

    [Fact]
    public void ThreeStations_ValidAndComplete()
    {
        var model = TemplateModel(3);
        model.Name = "Test stroj";
        model.Stations[1].DisplayName = "Luknja";
        model.Stations[2].Results[0] = new ResultModel { Name = "Premer", Unit = "mm", Decimals = 2, Lower = 9.9, Upper = 10.1 };
        var outDir = NewOutputDir("Tri");
        var r = ProjectGenerator.Generate(model, outDir, TemplatePaths.Dir);
        foreach (var i in r.Issues) _out.WriteLine(i.ToString());
        Assert.False(r.HasErrors);

        var code = AvcodeDocument.Load(Path.Combine(outDir, "Tri.avcode"));
        var hmi = AvhmiDocument.Load(Path.Combine(outDir, "Tri.avhmi"));
        foreach (var fn in new[] { "Station2Task", "Station3MainLoop", "CommunicationStation3", "Station2HmiUpdate", "Station3SettingsLoad", "Station2LanguageTexts" })
            Assert.NotNull(code.FindFunction(fn));
        Assert.True(code.FindGlobal("Station3")!.IsQueue);
        Assert.Equal("207", code.FindGlobal("CommunicationStation3ReadDB")!.Value);
        Assert.Equal("10.100000", code.FindGlobal("Station3Result1Upper")!.Value);
        var main = string.Join("\n", code.FindFunction("Main")!.Body);
        Assert.Contains("Station3Update", main);
        var hmiMain = string.Join("\n", code.FindFunction("HmiMain")!.Body);
        Assert.Contains("inStationIndex: 3", hmiMain);
        Assert.Contains("(inStation3Click or inStation3ClickC) ? 3", hmiMain);
        var save = string.Join("\n", code.FindFunction("SettingsSaveAll")!.Body);
        Assert.Contains("con_sv_station1_s3", save);

        foreach (var c in new[] { "Station2View", "Station3View", "NavStation3", "NavStation2Classic", "SettingsTabPageStation3", "SettingsCardImagesStation2", "SettingsCardStation3DiagSignals", "SettingsStation3ReadDB" })
            Assert.NotNull(hmi.FindControl(c));
        // nav: Station2 pred Station1 v XML (Dock=Top → nižje na zaslonu)
        Assert.True(hmi.GetControl("NavStation2").Start < hmi.GetControl("NavStation1").Start);
        Assert.True(hmi.GetControl("NavStation3").Start < hmi.GetControl("NavStation2").Start);
        Assert.Equal("Luknja", hmi.GetControl("NavStation2").GetProperty("Text"));

        var slo = File.ReadAllText(Path.Combine(outDir, "Files", "Lang", "Slovensko.xml"));
        Assert.Contains("<NavStation2>Luknja</NavStation2>", slo);
        Assert.Contains("<NavStation3>Postaja 3</NavStation3>", slo);
        Assert.Contains("<SettingsStation3Result1Label>1 – Premer [mm]</SettingsStation3Result1Label>", slo);
        Assert.Contains("<ProjectName>Test stroj</ProjectName>", slo);
        Assert.True(Directory.Exists(Path.Combine(outDir, "Recipes", "Station3")));
        Assert.True(Directory.Exists(Path.Combine(outDir, "SavedFiles", "Station2", "NOK")));
        _out.WriteLine(r.OutputDirectory);
    }

    [Fact]
    public void ThreeStations_MultiThread_IsDefault()
    {
        var model = TemplateModel(3);
        Assert.Equal(StationThreading.MultiThread, model.Threading);
        // stari JSON brez polja Threading -> MultiThread
        var json = model.ToJson().Replace("\"Threading\": \"MultiThread\",", "");
        Assert.DoesNotContain("Threading", json);
        Assert.Equal(StationThreading.MultiThread, VisionProject.FromJson(json).Threading);

        var outDir = NewOutputDir("Multi");
        var r = ProjectGenerator.Generate(model, outDir, TemplatePaths.Dir);
        Assert.False(r.HasErrors, string.Join("\n", r.Issues));
        var code = AvcodeDocument.Load(Path.Combine(outDir, "Multi.avcode"));
        for (var k = 1; k <= 3; k++)
        {
            Assert.True(code.FindFunction($"Station{k}Task")!.IsWorkerTask);
            Assert.Contains("\t\tinTimeout: 1000", code.FindFunction($"Station{k}MainLoop")!.Body);
        }
        Assert.Null(code.FindFunction("StationsTask"));
        // časovna omejitev preverjanja kamere je v predlogi (velja za oba načina)
        Assert.Contains("inStartTime: Station3LastCheckTime", string.Join("\n", code.FindFunction("Station3MainLoop")!.Body));
        Assert.Contains("inStation3LastCheckTime: con_mls_checktime", string.Join("\n", code.FindFunction("Station3MainLoopStep")!.Body));
    }

    [Fact]
    public void ThreeStations_SingleThread_OneWorkerCallsStationsInOrder()
    {
        var model = TemplateModel(3);
        model.Threading = StationThreading.SingleThread;
        Assert.Contains("\"Threading\": \"SingleThread\"", model.ToJson());
        Assert.Equal(StationThreading.SingleThread, VisionProject.FromJson(model.ToJson()).Threading);

        var outDir = NewOutputDir("Single");
        var r = ProjectGenerator.Generate(model, outDir, TemplatePaths.Dir);
        foreach (var i in r.Issues) _out.WriteLine(i.ToString());
        Assert.False(r.HasErrors);
        Assert.DoesNotContain(r.Issues, i => i.ToString().Contains(".avview"));

        var code = AvcodeDocument.Load(Path.Combine(outDir, "Single.avcode"));
        for (var k = 1; k <= 3; k++) Assert.Null(code.FindFunction($"Station{k}Task"));
        var workers = code.Functions.Where(f => f.IsWorkerTask).Select(f => f.Name).ToList();
        Assert.Equal(new[] { "Main", "StationsTask" }, workers.OrderBy(x => x, StringComparer.Ordinal).ToArray());

        var task = code.FindFunction("StationsTask")!;
        var calls = task.Body.Where(l => Regex.IsMatch(l, @"^\tStation\dMainLoop$")).Select(l => l.Trim()).ToList();
        Assert.Equal(new[] { "Station1MainLoop", "Station2MainLoop", "Station3MainLoop" }, calls);
        Assert.Contains("\tLoop", task.Body);
        Assert.Contains(task.Directives, d => d.StartsWith("//:TIP") && d.Contains("Station3MainLoop"));
        Assert.DoesNotContain("catch", string.Join("\n", task.Body));

        for (var k = 1; k <= 3; k++)
        {
            var loop = code.FindFunction($"Station{k}MainLoop")!;
            Assert.Contains($"\t\tinTimeout: {AvcodeGenerator.SingleThreadTriggerWaitMs}", loop.Body);
            Assert.DoesNotContain("\t\tinTimeout: 1000", loop.Body);
            Assert.Contains("catch IO_ERROR:", string.Join("\n", loop.Body));
        }
        var view = File.ReadAllText(Path.Combine(outDir, "Single.avview"));
        Assert.DoesNotContain("Start=\"Station1Task\"", view);
        Assert.Contains("Start=\"StationsTask\"", view);
        var guide = Directory.GetFiles(Path.Combine(outDir, "Navodila"), "*.md").Select(File.ReadAllText).ToList();
        Assert.Contains(guide, g => g.Contains("SingleThread"));
    }

    [Fact]
    public void OneStation_SingleThread_Valid()
    {
        var model = TemplateModel(1);
        model.Threading = StationThreading.SingleThread;
        var outDir = NewOutputDir("Single1");
        var r = ProjectGenerator.Generate(model, outDir, TemplatePaths.Dir);
        Assert.False(r.HasErrors, string.Join("\n", r.Issues));
        var code = AvcodeDocument.Load(Path.Combine(outDir, "Single1.avcode"));
        Assert.Null(code.FindFunction("Station1Task"));
        Assert.Equal(new[] { "\tStation1MainLoop" }, code.FindFunction("StationsTask")!.Body.Where(l => l.StartsWith("\tStation")).ToArray());
    }

    [Fact]
    public void AppSettings_DefaultLanguageAndTheme_NotOverwritten()
    {
        var outDir = NewOutputDir("Zacetne");
        ProjectGenerator.Generate(TemplateModel(2), outDir, TemplatePaths.Dir);
        var path = Path.Combine(outDir, "Files", "AppSettings.xml");
        var xml = System.Xml.Linq.XDocument.Load(path);
        Assert.Equal("Slovensko", xml.Root!.Element("Hmi")!.Element("Language")!.Value);
        Assert.Equal("Hidria svetla", xml.Root!.Element("Hmi")!.Element("Theme")!.Value);
        // vrednosti iz opisa (HMI kontrole z Output vezavo bi sicer vsilile svoje statične vrednosti)
        var m = TemplateModel(2);
        m.ApplyDefaults();
        m.Stations[1].AcquisitionMode = AcquisitionMode.GigECamera;
        m.Stations[1].CameraAddress = "192.168.0.77";
        m.Stations[0].AcquisitionMode = AcquisitionMode.Directory;
        m.Stations[0].ImageFolder = @"C:\Slike\Postaja 1";
        var outDir2 = NewOutputDir("ZacetneOpis");
        ProjectGenerator.Generate(m, outDir2, TemplatePaths.Dir);
        var x2 = System.Xml.Linq.XDocument.Load(Path.Combine(outDir2, "Files", "AppSettings.xml")).Root!;
        Assert.Equal(m.Plc.Ip, x2.Element("Communication")!.Element("IpAddress")!.Value);
        Assert.Equal(m.Stations[1].ReadDb.ToString(), x2.Element("Station2")!.Element("ReadDB")!.Value);
        Assert.Equal("GigE Camera", x2.Element("Station2")!.Element("AcquisitionMode")!.Value);
        Assert.Equal("192.168.0.77", x2.Element("Station2")!.Element("CameraAddress")!.Value);
        Assert.Equal("Directory", x2.Element("Station1")!.Element("AcquisitionMode")!.Value);
        Assert.Equal(@"C:\Slike\Postaja 1", x2.Element("Station1")!.Element("ImageFolder")!.Value);
        Assert.Equal("Slovensko", x2.Element("Hmi")!.Element("Language")!.Value);
        // XPath-i iz SettingsLoadAll
        var code = AvcodeDocument.Load(Path.Combine(outDir, "Zacetne.avcode"));
        var load = string.Join("\n", code.FindFunction("SettingsLoadAll")!.Body);
        Assert.Contains("inXPath: \"/Settings/Hmi/Language\"", load);
        Assert.Contains("inXPath: \"/Settings/Hmi/Theme\"", load);
        File.WriteAllText(path, "<Settings/>");
        ProjectGenerator.Generate(TemplateModel(2), outDir, TemplatePaths.Dir);
        Assert.Equal("<Settings/>", File.ReadAllText(path));
    }

    [Fact]
    public void ServisAvuser_CopiedFromTemplate_NotOverwritten()
    {
        // Files\Servis.avuser (gesla PasswordPanel) je v predlogi generatorja samo lokalno (.gitignore) - brez nje test nima kaj preveriti
        var src = Path.Combine(TemplatePaths.Dir, "Files", "Servis.avuser");
        if (!File.Exists(src)) return;
        var outDir = NewOutputDir("Gesla");
        ProjectGenerator.Generate(TemplateModel(2), outDir, TemplatePaths.Dir);
        var target = Path.Combine(outDir, "Files", "Servis.avuser");
        Assert.Equal(File.ReadAllBytes(src), File.ReadAllBytes(target));
        File.WriteAllBytes(target, new byte[] { 1, 2, 3 });
        ProjectGenerator.Generate(TemplateModel(2), outDir, TemplatePaths.Dir);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(target));
    }

    [Fact]
    public void ResultCountOutOfRange_IsRejected()
    {
        var m = TemplateModel(1);
        m.Stations[0].Results.Clear();
        Assert.Throws<InvalidDataException>(() => ProjectGenerator.Generate(m, NewOutputDir("X"), TemplatePaths.Dir));
        for (var r = 0; r < 17; r++) m.Stations[0].Results.Add(new ResultModel { Name = $"R{r + 1}", Unit = "mm" });
        Assert.Throws<InvalidDataException>(() => ProjectGenerator.Generate(m, NewOutputDir("Y"), TemplatePaths.Dir));
    }

    /// <summary>Postaja 1: 1 rezultat, postaja 2: 3 rezultati, postaja 3: 16 rezultatov.</summary>
    [Fact]
    public void ResultCounts_1_3_16_ValidAndComplete()
    {
        var model = TemplateModel(3);
        model.Stations[0].Results.RemoveAt(1);
        model.Stations[1].Results.Add(new ResultModel { Name = "Višina", Unit = "mm", Decimals = 1, Lower = 1, Upper = 2 });
        model.Stations[2].Results.Clear();
        for (var r = 1; r <= 16; r++) model.Stations[2].Results.Add(new ResultModel { Name = $"Mera {r}", Unit = "mm", Decimals = 2, Lower = r, Upper = 10 * r });
        var outDir = NewOutputDir("Rez");
        var res = ProjectGenerator.Generate(model, outDir, TemplatePaths.Dir);
        foreach (var i in res.Issues) _out.WriteLine(i.ToString());
        Assert.False(res.HasErrors);

        var code = AvcodeDocument.Load(Path.Combine(outDir, "Rez.avcode"));
        var hmi = AvhmiDocument.Load(Path.Combine(outDir, "Rez.avhmi"));
        string Body(string fn) => string.Join("\n", code.FindFunction(fn)!.Body);

        // postaja 1: brez rezultata 2
        Assert.Null(code.FindGlobal("Station1Result2Lower"));
        Assert.DoesNotContain("Result2", code.FindFunction("Station1Measure")!.Parameters);
        foreach (var f in code.Functions.Where(f => Regex.IsMatch(f.Name, @"Station1(?!\d)")))
            Assert.DoesNotContain(f.Body, l => !l.TrimStart().StartsWith("//") && Regex.IsMatch(l, @"[Rr]esult2(?!\d)"));
        Assert.Contains("Bool outIsBad = \"(inResult1 < inLower1 or inResult1 > inUpper1)\"", Body("Station1ProcessResult"));
        Assert.DoesNotContain("inSel", Body("Station1UpdateGraph"));
        Assert.DoesNotContain("con_s1_graphsel", Body("Station1UpdateGraph"));
        Assert.Contains("inSel: con_s1_graphsel", Body("Station2UpdateGraph"));
        Assert.Null(hmi.FindControl("SettingsStation1Result2Lower"));
        Assert.Contains("StringArray outGraphList = \"{inLabel1}\"", Body("Station1LanguageTexts"));
        // kartica »Zadnji rezultat«: brez vrstice 2, panel manjši, Trigger višje
        Assert.Null(hmi.FindControl("Station1LastResult2Value"));
        Assert.DoesNotContain("outResult2Text", Body("Station1HmiUpdate"));
        Assert.Equal("352, 132", hmi.GetControl("ControlsStation1").GetProperty("Size"));
        Assert.Equal("0, 142", hmi.GetControl("Station1ServicePanel").GetProperty("Location"));

        // postaja 2: rezultat 3
        Assert.Equal("2.000000", code.FindGlobal("Station2Result3Upper")!.Value);
        Assert.Contains("Real? outResult3", code.FindFunction("Station2Measure")!.Parameters);
        Assert.Contains("inOffset: 12", Body("CommunicationStation2"));
        Assert.Contains("String outResult3Text = \"(inResult3 < -100000000.0) ? \\\"---\\\" : inResult3Text\"", Body("Station2HmiUpdate"));
        Assert.Contains("inFractionalDigitCount: Station2Result3Decimals", Body("Station2HmiUpdate"));
        Assert.Equal("210, 158", hmi.GetControl("Station2LastResult3Value").GetProperty("Location"));
        Assert.Contains(hmi.Lines, l => l.Contains("Macro=\"Station2HmiUpdate\" Variable=\"con_s1_result3lastbg\""));
        Assert.Equal("352, 192", hmi.GetControl("ControlsStation2").GetProperty("Size"));
        Assert.Equal("0, 202", hmi.GetControl("Station2ServicePanel").GetProperty("Location"));
        Assert.Contains(hmi.Lines, l => l.Contains("Macro=\"Station2HmiUpdate\" Variable=\"con_s1_servicevisible\""));
        Assert.Contains("inString: Station2CameraExposureParam", Body("Station2CameraSetExposure"));
        Assert.Contains("(inSel == 3) ? inA3 : ((inSel == 2) ? inA2 : inA1)", Body("Station2UpdateGraph"));
        Assert.Contains("out10thColumn: con_s1_result3col", Body("Station2UpdateTable"));
        Assert.Contains("\"/Settings/Station2/Result3Decimals\"", Body("Station2SettingsLoad"));
        Assert.Contains("inChild", Body("Station2SettingsSave"));
        Assert.Contains(";Kot [°];Višina [mm]\"", Body("Station2ExportResults_Click"));
        Assert.NotNull(hmi.FindControl("SettingsStation2Result3Decimals"));
        Assert.Equal("3 – Višina [mm]", hmi.GetControl("SettingsStation2Result3Label").GetProperty("Text"));

        // postaja 3: 16 rezultatov (PLC @64, tabela do 16 stolpcev = rezultat 9)
        Assert.Contains("inOffset: 64", Body("CommunicationStation3"));
        Assert.Contains(".DBD64", Body("CommunicationStation3"));
        Assert.Contains("out16thColumn: con_s1_result9col", Body("Station3UpdateTable"));
        Assert.DoesNotContain("out17thColumn", Body("Station3UpdateTable"));
        // meje so v receptu (ne v AppSettings), decimalke/os grafa v AppSettings
        Assert.Equal(16, Regex.Matches(Body("Station3SettingsSave"), @"inChild\d: con_sv1_n_Result\d+Decimals").Count);
        Assert.DoesNotMatch(@"inChild\d: con_sv1_n_Result\d+(Lower|Upper)", Body("Station3SettingsSave"));
        Assert.Equal(32, Regex.Matches(Body("Station3RecipeWrite"), @"inChild\d: con_rcw_n_Result\d+(Lower|Upper)").Count);
        Assert.Contains("inXPath: \"/Recipe/Result16Upper\"", Body("Station3RecipeApply"));
        Assert.Contains("inXPath: \"/Settings/Station3/MeasureLineY\"", Body("Station3SettingsLoad"));
        Assert.Contains(hmi.GetControl("SettingsStation3Result16Lower").BlockLines, l => l.Contains("Macro=\"Station3RecipeApply\" Variable=\"con_rca_Result16Lower\""));
        var recipe = File.ReadAllText(Path.Combine(outDir, "Recipes", "Station3", "T001_P001.xml"));
        Assert.Contains("<Result16Upper>", recipe);
        Assert.DoesNotContain("MeasureLineY", recipe);
        Assert.NotNull(hmi.FindControl("SettingsStation3Result16Upper"));
        // diagnostika kamere: per postaja (funkcije, globali, kontrole, klic v catch)
        Assert.NotNull(code.FindFunction("Station3CameraDiagnostics"));
        Assert.NotNull(code.FindGlobal("Station3CameraGrabCount"));
        // podatki o kameri (model, serijska, firmware, temperatura, osvetlitev): branje ob povezavi v koraku postaje, imena parametrov v nastavitvah
        Assert.Contains("Station3CameraReadInfo", Body("Station3CameraSetup"));
        Assert.Contains("inParam: Station3CameraSerialParam", Body("Station3CameraReadInfo"));
        Assert.NotNull(hmi.FindControl("SettingsStation3CameraTemperatureParam"));
        // luč prek izhoda kamere (točka 14): prižig pred TriggerSoftware, ugasni po zajemu in ob povezavi
        Assert.Contains("Station3LightSet", Body("Station3Acquire"));
        Assert.Contains("Station3LightSet", Body("Station3CameraSetup"));
        Assert.Contains("inValue: Station3LightOutput", Body("Station3LightWrite"));
        Assert.NotNull(hmi.FindControl("SettingsStation3LightDelay"));
        Assert.NotNull(code.FindGlobal("Station3CameraTemperature"));
        Assert.Contains(hmi.GetControl("SettingsStation3CamModel").BlockLines, l => l.Contains("Macro=\"Station3CameraDiagnostics\" Variable=\"con_cmd_model\""));
        // catch IO_ERROR je na StationKMainLoop (ne na WORKERTASK StationKTask) - sicer se nit postaje ob prvi napaki kamere ustavi
        Assert.Contains("Station3CameraFault", Body("Station3MainLoop"));
        Assert.Contains("Station3CameraRecordError", Body("Station3CameraFault"));
        Assert.Contains("queue Peek_Timeout", Body("Station3MainLoop"));
        Assert.Contains("Station3CameraArmed", Body("Station3CameraSetup"));
        // Ready = 0 med ciklom (Station3Busy: trigger -> konec cikla / napaka)
        Assert.Contains("Station3Busy", Body("Station3Trigger"));
        Assert.Contains("Station3Busy", Body("Station3Cycle"));
        Assert.Contains("inBusy: Station3Busy", Body("CommunicationStation3"));
        Assert.DoesNotContain("catch IO_ERROR:", Body("Station3Task"));
        Assert.Contains(hmi.GetControl("SettingsStation3CamState").BlockLines, l => l.Contains("Macro=\"Station3CameraDiagnostics\" Variable=\"con_cmd_state\""));
        // programsko proženje: nastavitev kamere ob prvem zajemu, TriggerSoftware vsak cikel (naslov kamere postaje 3)
        Assert.Contains("inValue: \"Software\"", Body("Station3CameraSetup"));
        Assert.Contains("inAddress: Station3CameraAddress", Body("Station3CameraSetup"));
        Assert.Contains("inCommandName: \"TriggerSoftware\"", Body("Station3Acquire"));
        var grid = hmi.GetControl("Station3ResultsLogView");
        Assert.Equal(16, grid.BlockLines.Count(l => l.Contains("DetailedListViewColumn")));
        Assert.Contains(grid.BlockLines, l => l.Contains("Column16Items") && l.Contains("con_s1_result9col"));
        Assert.Contains("inLabel16: con_lng_SettingsStation3Result16Label", Body("Station3LanguageTexts"));
        Assert.Contains("(inSel == 16) ? inYMin16 : (", Body("Station3UpdateGraph"));
        Assert.Equal("152.6", hmi.GetControl("SettingsStation3Result14YMax").GetProperty("Value"));
        Assert.Equal("152.600000", code.FindGlobal("Station3Result14YMax")!.Value);
        Assert.Equal("False", hmi.GetControl("ButtonsPanel").GetProperty("AutoSize"));
        Assert.Equal("1730, 548", hmi.GetControl("SettingsCardStation3Measure").GetProperty("Size"));
        Assert.Equal("10, 716", hmi.GetControl("SettingsCardStation3Recipe").GetProperty("Location"));
        Assert.Equal("True", hmi.GetControl("SettingsTabPageStation3").GetProperty("AutoScroll"));

        // faza 3: PLC + navodila
        var scl = File.ReadAllText(Path.Combine(outDir, "PLC", "Rez_PLC.scl"));
        Assert.Contains("DATA_BLOCK \"VISION_Station1_Write\"", scl);
        Assert.Contains("Result : Array[1..1] of Real;", scl);   // _Write DB postaje z 1 rezultatom
        // _HMI DB postaje z 1 rezultatom: najmanj 2 elementa (TIA iz Array[1..1] ne naredi HMI polja)
        var hmiDb1 = scl.Substring(scl.IndexOf("DATA_BLOCK \"VISION_Station1_HMI\""));
        hmiDb1 = hmiDb1.Substring(0, hmiDb1.IndexOf("END_DATA_BLOCK"));
        Assert.Contains("Result : Array[1..2] of Real;", hmiDb1);
        Assert.Contains("Result : Array[1..3] of Real;", scl);
        Assert.Contains("Result : Array[1..16] of Real;", scl);
        Assert.Contains("\"FB_Vision_Station3_DB\"(Start := \"VISION_Station3_HMI\".Start,", scl);
        Assert.Contains("\"VISION_System\".AllReady := \"VISION_System\".Alive", scl);
        // rezultati element za elementom (TIA: "Invalid assignment" pri celem polju med _Write in _HMI)
        Assert.Contains("FOR #i := 1 TO 16 DO", scl);
        Assert.Contains("\"VISION_Station3_HMI\".Result[#i] := \"VISION_Station3_Write\".Result[#i];", scl);
        Assert.DoesNotContain(".Result := ", scl);
        Assert.Contains("AND \"VISION_Station3_HMI\".Ready AND \"VISION_Station3_HMI\".RecipeOk", scl);
        Assert.Equal(3, Regex.Matches(scl, "Alive := \"VISION_System\".Alive,").Count);
        Assert.True(scl.All(c => c < 128 || c == '﻿'), "SCL mora biti ASCII");
        Assert.Equal(Regex.Matches(scl, @"^DATA_BLOCK", RegexOptions.Multiline).Count, Regex.Matches(scl, @"^END_DATA_BLOCK", RegexOptions.Multiline).Count);
        var csv = File.ReadAllLines(Path.Combine(outDir, "PLC", "Rez_Signali.csv"));
        Assert.Contains(csv, l => l.StartsWith("Station3;") && l.Contains("DB206.DBD64;Real;Result[16];Mera 16 [mm]"));
        Assert.Equal(1 + 3 + 3 * 11 + (1 + 3 + 16), csv.Length);
        var plcDoc = File.ReadAllText(Path.Combine(outDir, "Navodila", "Rez_PLC_navodila.html"));
        Assert.Contains("DB204.DBD12", plcDoc);
        var vis = File.ReadAllText(Path.Combine(outDir, "Navodila", "Rez_Vision_navodila.md"));
        Assert.Contains("`outResult16`", vis);
        Assert.Contains("`Station3Measure`", vis);
        var sheet = File.ReadAllText(Path.Combine(outDir, "Navodila", "Rez_PLC_signali.md"));
        Assert.Contains("| DB201.DBX0.1 | Heartbeat.Live |", sheet);
        Assert.Contains("| DB206.DBD64 | Result[16] | Real |", sheet);
        Assert.True(sheet.IndexOf("DB202.DBB0") < sheet.IndexOf("DB203.DBB0") && sheet.IndexOf("DB203.DBB0") < sheet.IndexOf("DB204.DBB0"), "razvrščeno po DB");
        Assert.True(File.Exists(Path.Combine(outDir, "Navodila", "Rez_HMI_navodila.md")));
        foreach (var docx in new[] { "Rez_PLC_navodila.docx", "Rez_HMI_navodila.docx" })
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(outDir, "Navodila", docx));
            using var s = zip.GetEntry("word/document.xml")!.Open();
            var xml = System.Xml.Linq.XDocument.Load(s); // mora biti veljaven XML
            Assert.Contains("Station3", xml.ToString());
            Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        }

        var slo = File.ReadAllText(Path.Combine(outDir, "Files", "Lang", "Slovensko.xml"));
        Assert.DoesNotContain("SettingsStation1Result2Label", slo);
        Assert.Contains("<SettingsStation3Result16Label>16 – Mera 16 [mm]</SettingsStation3Result16Label>", slo);
        Assert.Equal(16, Regex.Matches(Regex.Match(slo, "<Station3ResultsLogView>.*</Station3ResultsLogView>").Value, "<Col>").Count);
        _out.WriteLine(res.OutputDirectory);
    }

    /// <summary>Aurora zahteva izvor žice pred porabnikom (napaka iz testa 1. 12. 2026: izraz z napisi pred Xml_Select… napisa rezultata 2).</summary>
    [Fact]
    public void Validator_ReportsWireUsedBeforeProducer()
    {
        var code = AvcodeDocument.Parse(new AuroraVisionGenerator.Core.Text.TextFile { Lines = {
            "public F()", "{", "	expression", "	{", "		String inA", "		String outB = \"inA\"", "	}", "	(", "		inA: con_x", "		outB: Nil", "	)", "",
            "	Foo", "	(", "		outV: con_x", "	)", "}" } });
        var hmi = AvhmiDocument.Parse(new AuroraVisionGenerator.Core.Text.TextFile { Lines = { "<HMI>", "</HMI>" } });
        Assert.Contains(ProjectValidator.Validate(code, hmi), i => i.Message.Contains("con_x je uporabljena pred svojim izvorom"));
    }

    /// <summary>Zaslon KTP700 (TIA Openness XML): veljaven XML, enolični ID-ji, tagi postaje od 0, ime/številka po postaji.</summary>
    [Fact]
    public void HmiScreen_PerStation_ValidXmlAndTags()
    {
        var m = TemplateModel(2);
        for (var r = 0; r < 4; r++) m.Stations[1].Results.Add(new ResultModel { Name = $"R{r + 3}", Unit = "mm", Decimals = 1 });
        var xml = AuroraVisionGenerator.Core.Generation.Plc.HmiScreenGenerator.Generate(m, 2);
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var ids = doc.Descendants().Select(e => (string?)e.Attribute("ID")).Where(i => i != null).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var screen = doc.Root!.Element("Hmi.Screen.Screen")!.Element("AttributeList")!;
        Assert.Equal("Vision_Station2", screen.Element("Name")!.Value);
        Assert.Equal("102", screen.Element("Number")!.Value);
        Assert.Contains("<Name>VISION_Station2_HMI_Result[0]</Name>", xml);
        Assert.Contains("<Name>VISION_Station2_HMI_Result[3]</Name>", xml);
        Assert.DoesNotContain("_Result[4]", xml);
        Assert.Contains("<Name>VISION_System_Alive</Name>", xml);
        Assert.DoesNotContain("VISION_Station1_", xml);
        Assert.Contains("Zadnji rezultat (1–4 od 6)", xml);
        Assert.Contains("<FormatPattern>9999.9</FormatPattern>", xml);

        // 2 rezultata: postavitev kot preizkušeni zaslon (brez »od«)
        var one = AuroraVisionGenerator.Core.Generation.Plc.HmiScreenGenerator.Generate(m, 1);
        System.Xml.Linq.XDocument.Parse(one);
        Assert.DoesNotContain(" od ", Regex.Match(one, "CardTitle_Res.*?</p>").Value);

        // generator zapiše zaslone v PLC\HMI_KTP700\Screens
        var outDir = NewOutputDir("Ktp");
        var res = ProjectGenerator.Generate(m, outDir, TemplatePaths.Dir);
        Assert.False(res.HasErrors, string.Join("\n", res.Issues));
        Assert.True(File.Exists(Path.Combine(outDir, "PLC", "HMI_KTP700", "Screens", "Vision_Station2.xml")));
        Assert.Contains("Zaslon KTP700", File.ReadAllText(Path.Combine(outDir, "Navodila", "Ktp_PLC_navodila.md")));
    }

    [Fact]
    public void Validator_ReportsPrevInNonStepFunction()
    {
        var code = AvcodeDocument.Parse(new AuroraVisionGenerator.Core.Text.TextFile { Lines = {
            "public F()", "{", "	expression", "	{", "		Integer inA", "		Bool outB = \"inA <> prev(inA, 0)\"", "	}", "	(", "		inA: 1", "		outB: Nil", "	)", "}" } });
        var hmi = AvhmiDocument.Parse(new AuroraVisionGenerator.Core.Text.TextFile { Lines = { "<HMI>", "</HMI>" } });
        Assert.Contains(ProjectValidator.Validate(code, hmi), i => i.Message.Contains("prev() v funkciji brez"));
    }
}
