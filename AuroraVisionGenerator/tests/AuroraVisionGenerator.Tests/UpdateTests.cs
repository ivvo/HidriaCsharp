using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Generation;
using AuroraVisionGenerator.Core.Merge;
using AuroraVisionGenerator.Core.Model;
using Xunit.Abstractions;

namespace AuroraVisionGenerator.Tests;

/// <summary>Faza 5: posodobitev generiranega projekta s tristranskim spajanjem.</summary>
public class UpdateTests
{
    private readonly ITestOutputHelper _out;
    public UpdateTests(ITestOutputHelper output) { _out = output; }

    private const string UserLine = "\t//MOJ ALGORITEM: rocna sprememba programerja strojnega vida";
    private const string UserGlobal = "extern public Real Station1MojParameter = 1.500000";

    private static string NewDir(string name)
    {
        var d = Path.Combine(Path.GetTempPath(), "AVG_tests", Guid.NewGuid().ToString("N")[..8], name);
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>Simulira ročne spremembe v Aurori: vrstica v Station1Measure, nov global, spremenjen napis na HMI.</summary>
    private static void UserEdits(string dir, string name)
    {
        var codePath = Path.Combine(dir, name + ".avcode");
        var code = Core.Text.TextFile.Load(codePath);
        var at = code.Lines.FindIndex(l => l.StartsWith("public Station1Measure("));
        Assert.Equal("{", code.Lines[at + 1]);
        code.Lines.Insert(at + 2, UserLine);
        code.Lines.Insert(1, UserGlobal);
        code.Save(codePath);
        var hmiPath = Path.Combine(dir, name + ".avhmi");
        var hmi = Core.Text.TextFile.Load(hmiPath);
        var t = hmi.Lines.FindIndex(l => l.Trim() == "<Text>Shrani nastavitve</Text>");
        Assert.True(t > 0);
        hmi.Lines[t] = hmi.Lines[t].Replace("Shrani nastavitve", "SHRANI VSE");
        hmi.Save(hmiPath);
    }

    private static VisionProject ModelB()
    {
        var m = GeneratorTests.TemplateModel(2);
        m.Stations[0].Results.Add(new ResultModel { Name = "Višina", Unit = "mm", Decimals = 2, Lower = 1, Upper = 5 });
        m.Stations[1].DisplayName = "Luknja";
        return m;
    }

    private void Report(UpdateResult r)
    {
        foreach (var x in r.Messages) _out.WriteLine(x);
        foreach (var x in r.Notes) _out.WriteLine("  " + x);
        foreach (var x in r.Conflicts) _out.WriteLine("KONFLIKT " + x);
        foreach (var x in r.Issues) _out.WriteLine(x.ToString());
    }

    [Fact]
    public void Generate_WritesBaselineAndModel()
    {
        var dir = NewDir("Proj");
        ProjectGenerator.Generate(GeneratorTests.TemplateModel(), dir, TemplatePaths.Dir);
        Assert.True(File.Exists(ProjectGenerator.ModelPath(dir)));
        Assert.Equal(File.ReadAllBytes(Path.Combine(dir, "Proj.avcode")), File.ReadAllBytes(Path.Combine(ProjectGenerator.BaselineDir(dir), "Proj.avcode")));
        Assert.True(File.Exists(Path.Combine(ProjectGenerator.BaselineDir(dir), "Files", "Lang", "Slovensko.xml")));
    }

    [Fact]
    public void SameModel_KeepsUserEditsWithoutConflicts()
    {
        var dir = NewDir("Proj");
        ProjectGenerator.Generate(GeneratorTests.TemplateModel(), dir, TemplatePaths.Dir);
        UserEdits(dir, "Proj");
        var before = File.ReadAllBytes(Path.Combine(dir, "Proj.avcode"));
        var r = ProjectUpdater.Update(dir, GeneratorTests.TemplateModel(), templateDirectory: TemplatePaths.Dir);
        Report(r);
        Assert.Empty(r.Conflicts);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(dir, "Proj.avcode")));
        Assert.Contains("SHRANI VSE", File.ReadAllText(Path.Combine(dir, "Proj.avhmi")));
        Assert.True(Directory.Exists(r.BackupDirectory));
    }

    [Fact]
    public void AddStationAndResult_MergesUserEdits()
    {
        var dir = NewDir("Proj");
        ProjectGenerator.Generate(GeneratorTests.TemplateModel(), dir, TemplatePaths.Dir);
        UserEdits(dir, "Proj");
        var r = ProjectUpdater.Update(dir, ModelB(), templateDirectory: TemplatePaths.Dir);
        Report(r);
        Assert.Empty(r.Conflicts);
        Assert.False(r.HasErrors);

        var code = AvcodeDocument.Load(Path.Combine(dir, "Proj.avcode"));
        var measure = code.FindFunction("Station1Measure")!;
        Assert.Contains(UserLine, measure.Body);                   // ročna sprememba ohranjena …
        Assert.Contains("Real? outResult3", measure.Parameters);   // … in sprememba generatorja dodana
        Assert.NotNull(code.FindFunction("Station2Measure"));
        Assert.Equal("1.500000", code.FindGlobal("Station1MojParameter")!.Value);
        Assert.Equal("5.000000", code.FindGlobal("Station1Result3Upper")!.Value);
        var hmi = File.ReadAllText(Path.Combine(dir, "Proj.avhmi"));
        Assert.Contains("SHRANI VSE", hmi);
        Assert.Contains("<Name>NavStation2</Name>", hmi);
        Assert.True(Directory.Exists(Path.Combine(dir, "Recipes", "Station2")));
        Assert.Contains("Station2", File.ReadAllText(Path.Combine(dir, "PLC", "Proj_PLC.scl")));
        // podmape PLC se posodobijo: zaslon KTP postaje 1 dobi rezultat 3, postaja 2 dobi svoj zaslon
        Assert.Contains("VISION_Station1_HMI_Result[2]", File.ReadAllText(Path.Combine(dir, "PLC", "HMI_KTP700", "Screens", "Vision_Station1.xml")));
        Assert.True(File.Exists(Path.Combine(dir, "PLC", "HMI_KTP700", "Screens", "Vision_Station2.xml")));
        Assert.Equal(2, ProjectUpdater.LoadStoredModel(dir).Stations.Count);

        // druga posodobitev z istim opisom: nič novega, brez konfliktov
        var r2 = ProjectUpdater.Update(dir, ModelB(), templateDirectory: TemplatePaths.Dir);
        Assert.Empty(r2.Conflicts);
        Assert.Contains(UserLine, AvcodeDocument.Load(Path.Combine(dir, "Proj.avcode")).FindFunction("Station1Measure")!.Body);
    }

    [Fact]
    public void BothChangedSameLine_IsConflict_UserVersionKept()
    {
        var b = new[] { "a", "b", "c" };
        var c = new[] { "a", "B-uporabnik", "c" };
        var n = new[] { "a", "B-generator", "c" };
        var conflicts = new List<MergeConflict>();
        var m = LineMerge.Merge3(b, c, n, conflicts, "x", "y");
        Assert.Equal(c, m);
        Assert.Single(conflicts);
        var m2 = LineMerge.Merge3(b, new[] { "a0", "a", "b", "c" }, new[] { "a", "b", "c", "d" }, conflicts, "x", "y");
        Assert.Equal(new[] { "a0", "a", "b", "c", "d" }, m2);
    }

    [Fact]
    public void RemovingStation_IsRefused()
    {
        var dir = NewDir("Proj");
        ProjectGenerator.Generate(ModelB(), dir, TemplatePaths.Dir);
        Assert.Throws<InvalidDataException>(() => ProjectUpdater.Update(dir, GeneratorTests.TemplateModel(1), templateDirectory: TemplatePaths.Dir));
    }

    [Fact]
    public void LegacyProject_UsesBaselineFromOldModel()
    {
        var dir = NewDir("Proj");
        ProjectGenerator.Generate(GeneratorTests.TemplateModel(), dir, TemplatePaths.Dir);
        UserEdits(dir, "Proj");
        Directory.Delete(Path.Combine(dir, ProjectGenerator.AvgDir), recursive: true);
        Assert.Throws<InvalidDataException>(() => ProjectUpdater.Update(dir, ModelB(), templateDirectory: TemplatePaths.Dir));
        var r = ProjectUpdater.Update(dir, ModelB(), GeneratorTests.TemplateModel(), TemplatePaths.Dir);
        Report(r);
        Assert.Empty(r.Conflicts);
        Assert.Contains(UserLine, AvcodeDocument.Load(Path.Combine(dir, "Proj.avcode")).FindFunction("Station1Measure")!.Body);
        Assert.True(ProjectUpdater.HasStoredModel(dir));
    }
}
