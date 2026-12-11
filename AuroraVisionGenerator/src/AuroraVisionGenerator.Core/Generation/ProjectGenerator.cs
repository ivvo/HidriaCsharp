using System.Text.RegularExpressions;
using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Avhmi;
using AuroraVisionGenerator.Core.Model;
using AuroraVisionGenerator.Core.Text;
using AuroraVisionGenerator.Core.Validation;

namespace AuroraVisionGenerator.Core.Generation;

public sealed class GenerationResult
{
    public string OutputDirectory { get; init; } = "";
    public string ProjectFile { get; init; } = "";
    public List<ValidationIssue> Issues { get; } = new();
    public List<string> Messages { get; } = new();
    public bool HasErrors => Issues.Any(i => i.Severity == IssueSeverity.Error);
}

/// <summary>
/// Iz modela in predloge (Template\HidriaVisionTemplate) zgenerira Aurora projekt v izhodno mapo:
/// .avproj/.avcode/.avhmi/.avview, Files\Lang, mape Files\Log, Recipes\&lt;Postaja&gt;, SavedFiles\&lt;Postaja&gt;\OK|NOK, Images.
/// </summary>
public static class ProjectGenerator
{
    public const string TemplateName = "HidriaVisionTemplate";

    /// <summary>Mapa predloge: ob .exe (Template\…) ali navzgor po drevesu (razvoj).</summary>
    public static string FindTemplateDirectory()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var t = Path.Combine(d.FullName, "Template", TemplateName);
            if (File.Exists(Path.Combine(t, TemplateName + ".avcode"))) return t;
            d = d.Parent;
        }
        throw new DirectoryNotFoundException($"Predloga Template\\{TemplateName} ni najdena.");
    }

    public static GenerationResult Generate(VisionProject model, string outputDirectory, string? templateDirectory = null)
    {
        model.ApplyDefaults();
        var errors = model.Check();
        if (errors.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));

        var tpl = templateDirectory ?? FindTemplateDirectory();
        var name = SafeFileName(Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputDirectory))));
        Directory.CreateDirectory(outputDirectory);
        var code = AvcodeDocument.Load(Path.Combine(tpl, TemplateName + ".avcode"));
        AvcodeGenerator.Generate(code, model);
        var hmi = AvhmiDocument.Load(Path.Combine(tpl, TemplateName + ".avhmi"));
        AvhmiGenerator.Generate(hmi, model);
        var view = ViewText(File.ReadAllText(Path.Combine(tpl, TemplateName + ".avview")), model);

        var result = new GenerationResult { OutputDirectory = Path.GetFullPath(outputDirectory), ProjectFile = Path.Combine(Path.GetFullPath(outputDirectory), name + ".avproj") };
        result.Messages.AddRange(model.Warnings().Select(w => "OPOZORILO: " + w));
        result.Issues.AddRange(ProjectValidator.Validate(code, hmi, view));
        hmi.EnsureWellFormedXml();

        code.Save(Path.Combine(outputDirectory, name + ".avcode"));
        hmi.Save(Path.Combine(outputDirectory, name + ".avhmi"));
        CopyText(Path.Combine(tpl, TemplateName + ".avview"), Path.Combine(outputDirectory, name + ".avview"), s => ViewText(s, model));
        CopyText(Path.Combine(tpl, TemplateName + ".avproj"), result.ProjectFile, s => s
            .Replace($"Name=\"{TemplateName}\"", $"Name=\"{name}\"")
            .Replace($"Path=\"{TemplateName}.", $"Path=\"{name}."));

        foreach (var lang in Directory.GetFiles(Path.Combine(tpl, "Files", "Lang"), "*.xml"))
            LanguageFileGenerator.Generate(TextFile.Load(lang), model).Save(Path.Combine(outputDirectory, "Files", "Lang", Path.GetFileName(lang)));

        Directory.CreateDirectory(Path.Combine(outputDirectory, "Files", "Log"));
        // gesla za Nastavitve (PasswordPanel, CredentialsFileName = Files\Servis.avuser): kopija iz predloge, če obstaja; obstoječe se ne prepiše
        foreach (var u in Directory.GetFiles(Path.Combine(tpl, "Files"), "*.avuser"))
        {
            var target = Path.Combine(outputDirectory, "Files", Path.GetFileName(u));
            if (!File.Exists(target)) File.Copy(u, target);
        }
        // začetne nastavitve (prvi zagon): vse vrednosti iz opisa (PLC, postaje, jezik, tema …) – HMI kontrole z Output vezavo
        // bi sicer ob zagonu vsilile svoje statične vrednosti (prazna mapa slik, način zajema Directory); obstoječe datoteke ne prepiše
        var settings = Path.Combine(outputDirectory, "Files", "AppSettings.xml");
        if (!File.Exists(settings)) File.WriteAllText(settings, DefaultSettingsXml(code), new System.Text.UTF8Encoding(false));
        var recipeTemplate = Directory.GetFiles(Path.Combine(tpl, "Recipes", "Station1"), "*.xml");
        for (var k = 1; k <= model.Stations.Count; k++)
        {
            var rd = Path.Combine(outputDirectory, "Recipes", $"Station{k}");
            Directory.CreateDirectory(rd);
            // privzeti recept: meje rezultatov postaje iz opisa (predloga ima le rezultata 1 in 2)
            foreach (var r in recipeTemplate)
            {
                var target = Path.Combine(rd, Path.GetFileName(r));
                if (!File.Exists(target)) File.WriteAllText(target, DefaultRecipe(model.Stations[k - 1]), new System.Text.UTF8Encoding(false));
            }
            Directory.CreateDirectory(Path.Combine(outputDirectory, "SavedFiles", $"Station{k}", "OK"));
            Directory.CreateDirectory(Path.Combine(outputDirectory, "SavedFiles", $"Station{k}", "NOK"));
        }
        CopyDirectory(Path.Combine(tpl, "Images"), Path.Combine(outputDirectory, "Images"));

        // faza 3: PLC (SCL + seznam signalov) in navodila
        var plcDir = Path.Combine(outputDirectory, "PLC");
        var docDir = Path.Combine(outputDirectory, "Navodila");
        Directory.CreateDirectory(plcDir);
        Directory.CreateDirectory(docDir);
        var scl = Path.Combine(plcDir, name + "_PLC.scl");
        var csv = Path.Combine(plcDir, name + "_Signali.csv");
        WriteUtf8Bom(scl, Plc.PlcSclGenerator.Generate(model));
        WriteUtf8Bom(csv, Plc.SignalListGenerator.Generate(model));
        // zaslon KTP700 (TIA Openness XML za uvoz s TIA_ToolKit), en na postajo
        var screens = new List<string>();
        for (var k = 1; k <= model.Stations.Count; k++)
        {
            var sp = Path.Combine(plcDir, Plc.HmiScreenGenerator.RelativePath(k));
            Directory.CreateDirectory(Path.GetDirectoryName(sp)!);
            WriteUtf8Bom(sp, Plc.HmiScreenGenerator.Generate(model, k));
            screens.Add(sp);
        }
        string Rel(string p) => Path.GetRelativePath(result.OutputDirectory, p);
        var locked = new List<string>();
        foreach (var (doc, file) in new[] { (Docs.ProjectDocsGenerator.PlcGuide(model, Rel(result.ProjectFile), Rel(scl), Rel(csv)), "PLC_navodila"), (Docs.ProjectDocsGenerator.HmiGuide(model, Rel(result.ProjectFile)), "HMI_navodila"), (Docs.ProjectDocsGenerator.PlcSignalsSheet(model), "PLC_signali"), (Docs.ProjectDocsGenerator.VisionGuide(model, Rel(result.ProjectFile)), "Vision_navodila") })
        {
            // dokument, odprt v Wordu / brskalniku, je zaklenjen – preskoči z opozorilom, ne ustavi generiranja
            void Doc(string path, Action write)
            {
                try { write(); }
                catch (IOException) { locked.Add(Rel(path)); }
            }
            var basePath = Path.Combine(docDir, $"{name}_{file}");
            Doc(basePath + ".md", () => WriteUtf8Bom(basePath + ".md", doc.ToMarkdown()));
            Doc(basePath + ".html", () => WriteUtf8Bom(basePath + ".html", doc.ToHtml()));
            Doc(basePath + ".docx", () => File.WriteAllBytes(basePath + ".docx", doc.ToDocx()));
        }

        // faza 5: baseline za kasnejšo posodobitev (Posodobi projekt) – opis + nedotaknjene generirane datoteke
        WriteBaseline(outputDirectory, name, model, tpl);

        result.Messages.Add($"Projekt: {result.ProjectFile}");
        result.Messages.Add($"Postaj: {model.Stations.Count}, rezultatov: {model.Stations.Sum(s => s.Results.Count)}; mape Files\\Log, Recipes\\StationN, SavedFiles\\StationN\\OK|NOK ustvarjene.");
        result.Messages.Add($"PLC: {Rel(scl)}, {Rel(csv)}; zasloni KTP700: {string.Join(", ", screens.Select(Rel))}; navodila: Navodila\\{name}_PLC_navodila, {name}_PLC_signali, {name}_Vision_navodila, {name}_HMI_navodila (.docx, .html, .md)");
        foreach (var l in locked) result.Messages.Add($"OPOZORILO: {l} je odprta v drugem programu (Word?) – ni posodobljena. Zapri jo in generiraj znova.");
        return result;
    }

    /// <summary>Vsebina recepta postaje (kot ga zapiše StationKRecipeWrite): spodnja in zgornja meja vsakega rezultata.</summary>
    public static string DefaultRecipe(StationModel station)
    {
        static string F(double v) => v.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder("<?xml version=\"1.0\"?>\r\n<Recipe>\r\n");
        for (var r = 1; r <= station.Results.Count; r++)
        {
            var res = station.Results[r - 1];
            sb.Append($"\t<Result{r}Lower>{F(res.Lower)}</Result{r}Lower>\r\n\t<Result{r}Upper>{F(res.Upper)}</Result{r}Upper>\r\n");
        }
        return sb.Append("</Recipe>\r\n").ToString();
    }

    /// <summary>
    /// Začetni Files\AppSettings.xml: vsa polja, ki jih nalagata SettingsLoadAll in Station&lt;K&gt;SettingsLoad
    /// (pari inXPath "/Settings/&lt;Skupina&gt;/&lt;Polje&gt;" + inDefault &lt;global&gt;), z vrednostmi globalov generiranega
    /// projekta (= vrednosti iz opisa AVG). Potrebno, ker HMI kontrola z Output vezavo ob zagonu globalu vsili svojo
    /// statično vrednost (prazna mapa, Selection 0) – vrednosti iz opisa pridejo v projekt samo prek nastavitev.
    /// Globali brez privzete vrednosti se izpustijo.
    /// </summary>
    public static string DefaultSettingsXml(AvcodeDocument code)
    {
        var lines = code.ToTextFile().Lines;
        var groups = new List<(string Area, List<(string Field, string Global)> Fields)>();
        var seen = new HashSet<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var m = SettingsXPathRx.Match(lines[i]);
            if (!m.Success) continue;
            string? global = null;
            for (var j = i + 1; j < Math.Min(i + 4, lines.Count) && global == null; j++)
            {
                var d = SettingsDefaultRx.Match(lines[j]);
                if (d.Success) global = d.Groups[1].Value;
            }
            var area = m.Groups[1].Value;
            if (global == null || !seen.Add(area + "/" + m.Groups[2].Value)) continue;
            var fields = groups.FirstOrDefault(x => x.Area == area).Fields;
            if (fields == null) { fields = new List<(string, string)>(); groups.Add((area, fields)); }
            fields.Add((m.Groups[2].Value, global));
        }
        var sb = new System.Text.StringBuilder("<?xml version=\"1.0\"?>\r\n<Settings>\r\n");
        foreach (var (area, fields) in groups)
        {
            var body = new System.Text.StringBuilder();
            foreach (var (field, global) in fields)
            {
                // inDefault je global (npr. CommunicationStation2ReadDB) ali žica s pretvorbo (Directory/GevAddress → con_ld1_d_…);
                // v drugem primeru velja konvencija global = <Skupina><Polje>. Vrednost iz vrstice (AvcodeGlobal.Value ostane
                // vrednost predloge, generator spremeni le Line).
                var gl = code.FindGlobal(global) ?? code.FindGlobal(area + field);
                var vm = gl != null ? GlobalValueRx.Match(gl.Line) : Match.Empty;
                if (vm.Success) body.Append($"\t\t<{field}>{System.Security.SecurityElement.Escape(Unquote(vm.Groups[1].Value.Trim()))}</{field}>\r\n");
            }
            if (body.Length > 0) sb.Append($"\t<{area}>\r\n").Append(body).Append($"\t</{area}>\r\n");
        }
        return sb.Append("</Settings>\r\n").ToString();
    }

    private static readonly Regex SettingsXPathRx = new(@"inXPath:\s*""/Settings/(\w+)/(\w+)""", RegexOptions.Compiled);
    private static readonly Regex SettingsDefaultRx = new(@"^\s*inDefault:\s*(\w+)\s*$", RegexOptions.Compiled);
    private static readonly Regex GlobalValueRx = new(@"^extern public \S+ \w+ = (.+)$", RegexOptions.Compiled);

    private static string Unquote(string literal) =>
        literal.Length >= 2 && literal[0] == '"' && literal[^1] == '"'
            ? literal[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\")
            : literal;

    /// <summary>.avview (predogled) se sklicuje na nit Station1Task; v načinu ene niti je to StationsTask.</summary>
    private static string ViewText(string s, VisionProject model) =>
        model.Threading == StationThreading.SingleThread ? s.Replace("Start=\"Station1Task\"", "Start=\"StationsTask\"") : s;

    private static void WriteUtf8Bom(string path, string text) => File.WriteAllText(path, text, new System.Text.UTF8Encoding(true));

    /// <summary>Mapa generatorja v projektu (opis, baseline, varnostne kopije posodobitev).</summary>
    public const string AvgDir = ".avg";
    public static string ModelPath(string projectDir) => Path.Combine(projectDir, AvgDir, "model.avg.json");
    public static string BaselineDir(string projectDir) => Path.Combine(projectDir, AvgDir, "baseline");

    /// <summary>Datoteke, ki jih uporabnik ureja v Aurori in se pri posodobitvi spajajo (relativne poti).</summary>
    public static List<string> MergedFiles(string dir, string name)
    {
        var list = new List<string> { name + ".avcode", name + ".avhmi", name + ".avview", name + ".avproj" };
        var lang = Path.Combine(dir, "Files", "Lang");
        if (Directory.Exists(lang))
            list.AddRange(Directory.GetFiles(lang, "*.xml").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(f => Path.Combine("Files", "Lang", Path.GetFileName(f))));
        return list.Where(f => File.Exists(Path.Combine(dir, f))).ToList();
    }

    private static void WriteBaseline(string outputDirectory, string name, VisionProject model, string tpl)
    {
        var bd = BaselineDir(outputDirectory);
        if (Directory.Exists(bd)) Directory.Delete(bd, recursive: true);
        foreach (var rel in MergedFiles(outputDirectory, name))
        {
            var target = Path.Combine(bd, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(outputDirectory, rel), target);
        }
        model.SaveJson(ModelPath(outputDirectory));
        var ver = Path.Combine(tpl, "TEMPLATE_VERSION.txt");
        if (File.Exists(ver)) File.Copy(ver, Path.Combine(outputDirectory, AvgDir, "TEMPLATE_VERSION.txt"), overwrite: true);
        File.WriteAllText(Path.Combine(outputDirectory, AvgDir, "README.txt"),
            "Mapa generatorja AVG: model.avg.json = opis, iz katerega je projekt generiran; baseline\\ = nedotaknjeni generirani datoteki\r\n" +
            "(osnova za Posodobi projekt – tvoje spremembe se zaznajo kot razlika do baseline); backup_* = stanje pred posodobitvijo.\r\nNe brisi in ne urejaj.\r\n");
    }

    private static void CopyText(string from, string to, Func<string, string> transform)
    {
        var f = TextFile.Load(from);
        f.Lines = transform(f.Text).Split(f.NewLine).ToList();
        f.Save(to);
    }

    private static void CopyDirectory(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), overwrite: true);
    }

    public static string SafeFileName(string name)
    {
        var s = Regex.Replace(name.Trim(), @"[^A-Za-z0-9_\-]", "_");
        return s.Length == 0 ? "AuroraProject" : s;
    }
}
