using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Avhmi;
using AuroraVisionGenerator.Core.Text;
using AuroraVisionGenerator.Core.Validation;
using Xunit.Abstractions;

namespace AuroraVisionGenerator.Tests;

public static class TemplatePaths
{
    /// <summary>Mapa predloge (Template\HidriaVisionTemplate) – poišče se navzgor od mape testov.</summary>
    public static string Dir
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "Template", "HidriaVisionTemplate"))) d = d.Parent;
            return d == null ? throw new DirectoryNotFoundException("Template\\HidriaVisionTemplate ni najdena.") : Path.Combine(d.FullName, "Template", "HidriaVisionTemplate");
        }
    }
    public static string Avcode => Path.Combine(Dir, "HidriaVisionTemplate.avcode");
    public static string Avhmi => Path.Combine(Dir, "HidriaVisionTemplate.avhmi");
    public static string Avview => Path.Combine(Dir, "HidriaVisionTemplate.avview");
}

public class TemplateTests
{
    private readonly ITestOutputHelper _out;
    public TemplateTests(ITestOutputHelper output) { _out = output; }

    [Fact]
    public void Avcode_RoundTrip_IsByteIdentical()
    {
        var original = File.ReadAllBytes(TemplatePaths.Avcode);
        var doc = AvcodeDocument.Parse(TextFile.Parse(original));
        Assert.Equal(original, doc.ToTextFile().ToBytes());
    }

    [Fact]
    public void Avhmi_RoundTrip_IsByteIdentical()
    {
        var original = File.ReadAllBytes(TemplatePaths.Avhmi);
        var doc = AvhmiDocument.Parse(TextFile.Parse(original));
        Assert.True(doc.File.HasBom);
        Assert.Equal("\r\n", doc.File.NewLine);
        Assert.Equal(original, doc.File.ToBytes());
        doc.EnsureWellFormedXml();
    }

    [Fact]
    public void Avcode_Structure_MatchesTemplate()
    {
        var doc = AvcodeDocument.Load(TemplatePaths.Avcode);
        var fns = doc.Functions.ToList();
        _out.WriteLine($"funkcij: {fns.Count}, globalov: {doc.Globals.Count()}");
        Assert.Contains(fns, f => f.Name == "Main" && f.IsWorkerTask);
        Assert.Contains(fns, f => f.Name == "Station1Task" && f.IsWorkerTask);
        Assert.Contains(fns, f => f.Name == "CommunicationStation1");
        Assert.True(doc.FindFunction("Station1ClearResults")!.IsEventHandler);
        Assert.True(doc.FindFunction("Station1Acquire")!.IsStep);
        Assert.Equal("inAcquisitionMode", doc.FindFunction("Station1Acquire")!.StepOn);
        Assert.Contains(doc.FindFunction("Station1Measure")!.ParameterList, p => p.Name == "outResult2" && p.Type == "Real?");
        Assert.True(doc.FindGlobal("Station1")!.IsQueue);
        Assert.Equal("\"Slovensko\"", doc.FindGlobal("HmiLanguage")!.Value);
        Assert.DoesNotContain(fns, f => f.Name.Contains("Station2"));
    }

    [Fact]
    public void Avhmi_Controls_AreFoundByName()
    {
        var doc = AvhmiDocument.Load(TemplatePaths.Avhmi);
        var nav = doc.GetControl("NavStation1");
        Assert.Equal("MultiPanelSwitchButton", nav.Tag);
        Assert.NotNull(nav.GetProperty("Size"));
        var grid = doc.GetControl("Station1ResultsLogView");
        Assert.Equal("DetailedListView", grid.Tag);
        Assert.Null(doc.FindControl("Tip")); // stolpec tabele ni kontrola
        Assert.Equal("TabPage", doc.GetControl("SettingsTabPageStation1").Tag);
        _out.WriteLine($"kontrol: {doc.Controls.Count()}, vezav: {doc.Bindings.Count()}");
    }

    [Fact]
    public void Validator_Template_HasNoErrors()
    {
        var issues = ProjectValidator.Validate(AvcodeDocument.Load(TemplatePaths.Avcode), AvhmiDocument.Load(TemplatePaths.Avhmi), File.ReadAllText(TemplatePaths.Avview));
        foreach (var i in issues) _out.WriteLine(i.ToString());
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Validator_DetectsBrokenBindingAndDuplicateWire()
    {
        var code = AvcodeDocument.Load(TemplatePaths.Avcode);
        var hmi = AvhmiDocument.Load(TemplatePaths.Avhmi);
        var i = hmi.Lines.FindIndex(l => l.Contains("Macro=\"HmiThemeColors\" Variable=\"con_thm_bg\""));
        hmi.Lines[i] = hmi.Lines[i].Replace("con_thm_bg", "con_thm_ne_obstaja");
        var fn = code.FindFunction("Station1UpdateGraph")!;
        var j = fn.Body.FindIndex(l => l.StartsWith("\t\tout") && l.Contains(": con_"));
        fn.Body.Insert(j + 1, fn.Body[j]);
        var issues = ProjectValidator.Validate(code, hmi);
        Assert.Contains(issues, x => x.Message.Contains("con_thm_ne_obstaja"));
        Assert.Contains(issues, x => x.Message.StartsWith("Station1UpdateGraph") && x.Message.Contains("izvore"));
    }
}
