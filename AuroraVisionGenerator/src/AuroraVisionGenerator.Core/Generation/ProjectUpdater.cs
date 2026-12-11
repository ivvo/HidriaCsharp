using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Avhmi;
using AuroraVisionGenerator.Core.Merge;
using AuroraVisionGenerator.Core.Model;
using AuroraVisionGenerator.Core.Text;
using AuroraVisionGenerator.Core.Validation;

namespace AuroraVisionGenerator.Core.Generation;

public sealed class UpdateResult
{
    public string ProjectDirectory { get; init; } = "";
    public string BackupDirectory { get; set; } = "";
    public List<MergeConflict> Conflicts { get; } = new();
    public List<string> Notes { get; } = new();
    public List<string> Messages { get; } = new();
    public List<ValidationIssue> Issues { get; } = new();
    public bool HasErrors => Issues.Any(i => i.Severity == IssueSeverity.Error);
}

/// <summary>
/// Posodobitev obstoječega generiranega projekta (faza 5): tristransko spajanje
/// baseline (kar je generator nazadnje ustvaril) → trenutno (projekt z ročnimi spremembami) → novo (generator iz novega opisa).
/// Ročne spremembe (algoritem v StationKMeasure, novi globali, HMI popravki …) se ohranijo; konflikti se poročajo.
/// Podprto: postaje dodane na konec, spremembe rezultatov / imen / DB / PLC. Brisanje postaj ni podprto (ID-ji StationK bi se premaknili).
/// </summary>
public static class ProjectUpdater
{
    public static bool HasStoredModel(string projectDir) => File.Exists(ProjectGenerator.ModelPath(projectDir));
    public static VisionProject LoadStoredModel(string projectDir) => VisionProject.LoadJson(ProjectGenerator.ModelPath(projectDir));

    public static string ProjectName(string projectDir)
    {
        var projs = Directory.GetFiles(projectDir, "*.avproj");
        if (projs.Length != 1) throw new InvalidDataException($"V mapi {projectDir} mora biti natanko ena .avproj datoteka (najdenih {projs.Length}).");
        return Path.GetFileNameWithoutExtension(projs[0]);
    }

    /// <param name="legacyOldModel">Opis, iz katerega je bil projekt generiran – samo za projekte brez mape .avg (generirane pred fazo 5).</param>
    public static UpdateResult Update(string projectDir, VisionProject newModel, VisionProject? legacyOldModel = null, string? templateDirectory = null)
    {
        projectDir = Path.GetFullPath(projectDir);
        var name = ProjectName(projectDir);
        var stored = HasStoredModel(projectDir);
        var oldModel = stored ? LoadStoredModel(projectDir)
            : legacyOldModel ?? throw new InvalidDataException("Projekt nima mape .avg (generiran pred fazo 5): izberi opis (.avg.json), iz katerega je bil generiran.");
        oldModel.ApplyDefaults();
        newModel.ApplyDefaults();
        var errors = newModel.Check();
        if (errors.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        if (newModel.Stations.Count < oldModel.Stations.Count)
            throw new InvalidDataException($"Brisanje postaj ni podprto (projekt ima {oldModel.Stations.Count} postaj, nov opis {newModel.Stations.Count}): " +
                "ID-ji StationK bi se premaknili in algoritmi bi pristali na napačni postaji. Postaje dodajaj samo na konec.");

        var result = new UpdateResult { ProjectDirectory = projectDir };
        var tpl = templateDirectory ?? ProjectGenerator.FindTemplateDirectory();
        var tmp = Path.Combine(Path.GetTempPath(), "AVG_update", Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // baseline
            string baseDir;
            if (stored) baseDir = ProjectGenerator.BaselineDir(projectDir);
            else
            {
                var bdir = Path.Combine(tmp, "base", name);
                ProjectGenerator.Generate(oldModel, bdir, tpl);
                baseDir = bdir;
                result.Messages.Add("Projekt nima baseline (generiran pred fazo 5): baseline ustvarjen iz izbranega starega opisa in trenutne predloge – razlike zaradi kasnejših sprememb predloge so lahko prikazane kot tvoje spremembe.");
            }

            // novo
            var newDir = Path.Combine(tmp, "new", name);
            var gen = ProjectGenerator.Generate(newModel, newDir, tpl);

            // varnostna kopija
            var backup = Path.Combine(projectDir, ProjectGenerator.AvgDir, "backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            result.BackupDirectory = backup;
            foreach (var rel in ProjectGenerator.MergedFiles(projectDir, name))
                CopyFile(Path.Combine(projectDir, rel), Path.Combine(backup, rel));
            CopyTree(Path.Combine(projectDir, "PLC"), Path.Combine(backup, "PLC"), overwrite: true);
            CopyTree(Path.Combine(projectDir, "Navodila"), Path.Combine(backup, "Navodila"), overwrite: true);
            if (stored)
            {
                CopyFile(ProjectGenerator.ModelPath(projectDir), Path.Combine(backup, ".avg", "model.avg.json"));
                CopyTree(ProjectGenerator.BaselineDir(projectDir), Path.Combine(backup, ".avg", "baseline"), overwrite: true);
            }

            // spajanje
            var merged = new Dictionary<string, TextFile>();
            foreach (var rel in ProjectGenerator.MergedFiles(newDir, name))
            {
                var n = TextFile.Load(Path.Combine(newDir, rel));
                var cPath = Path.Combine(projectDir, rel);
                var bPath = Path.Combine(baseDir, rel);
                TextFile output;
                if (!File.Exists(cPath)) { output = n; result.Notes.Add($"{rel}: nova datoteka"); }
                else
                {
                    var c = TextFile.Load(cPath);
                    if (!File.Exists(bPath))
                    {
                        output = c;
                        if (!c.Lines.SequenceEqual(n.Lines)) result.Conflicts.Add(new MergeConflict(rel, "cela datoteka", "ni v baseline – obdržana tvoja različica"));
                    }
                    else
                    {
                        var b = TextFile.Load(bPath);
                        if (c.Lines.SequenceEqual(b.Lines)) output = Keep(n, c);
                        else if (n.Lines.SequenceEqual(b.Lines) || n.Lines.SequenceEqual(c.Lines)) { output = c; result.Notes.Add($"{rel}: tvoje spremembe ohranjene (generator je ne spreminja)"); }
                        else if (rel.EndsWith(".avcode", StringComparison.OrdinalIgnoreCase))
                            output = AvcodeMerge.Merge(b, c, n, rel, result.Conflicts, result.Notes);
                        else
                        {
                            var before = result.Conflicts.Count;
                            output = Keep(new TextFile { Lines = LineMerge.Merge3(b.Lines, c.Lines, n.Lines, result.Conflicts, rel, "vrstice") }, c);
                            if (result.Conflicts.Count == before) result.Notes.Add($"{rel}: tvoje spremembe spojene s spremembami generatorja");
                        }
                    }
                }
                merged[rel] = output;
            }

            // preverba pred zapisom
            var code = AvcodeDocument.Parse(merged[name + ".avcode"]);
            var hmi = AvhmiDocument.Parse(merged[name + ".avhmi"]);
            var view = merged.TryGetValue(name + ".avview", out var v) ? v.Text : null;
            result.Issues.AddRange(ProjectValidator.Validate(code, hmi, view));
            try { hmi.EnsureWellFormedXml(); }
            catch (Exception ex) { result.Issues.Add(new ValidationIssue(IssueSeverity.Error, $".avhmi po spajanju ni veljaven XML: {ex.Message}")); }

            foreach (var (rel, f) in merged) f.Save(Path.Combine(projectDir, rel));

            // izpeljane datoteke (PLC, navodila) – vedno nove; nove mape (postaje) – kopiraj, kar manjka
            var locked = new List<string>();
            foreach (var d in new[] { "PLC", "Navodila" })
                foreach (var f in Directory.GetFiles(Path.Combine(newDir, d), "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(newDir, f);   // npr. PLC\HMI_KTP700\Screens\Vision_Station1.xml
                    try { CopyFile(f, Path.Combine(projectDir, rel)); }
                    catch (IOException) { locked.Add(rel); }
                }
            CopyMissing(newDir, projectDir, newDir);

            // nov baseline + opis
            var bd = ProjectGenerator.BaselineDir(projectDir);
            if (Directory.Exists(bd)) Directory.Delete(bd, recursive: true);
            CopyTree(ProjectGenerator.BaselineDir(newDir), bd, overwrite: true);
            CopyFile(ProjectGenerator.ModelPath(newDir), ProjectGenerator.ModelPath(projectDir));
            var ver = Path.Combine(newDir, ProjectGenerator.AvgDir, "TEMPLATE_VERSION.txt");
            if (File.Exists(ver)) CopyFile(ver, Path.Combine(projectDir, ProjectGenerator.AvgDir, "TEMPLATE_VERSION.txt"));
            CopyFile(Path.Combine(newDir, ProjectGenerator.AvgDir, "README.txt"), Path.Combine(projectDir, ProjectGenerator.AvgDir, "README.txt"));

            var added = newModel.Stations.Count - oldModel.Stations.Count;
            result.Messages.Add($"Posodobljeno: {projectDir} ({oldModel.Stations.Count} → {newModel.Stations.Count} postaj{(added > 0 ? $", dodanih {added}" : "")}).");
            result.Messages.Add($"Varnostna kopija: {backup}");
            result.Messages.AddRange(gen.Messages.Where(m => m.StartsWith("PLC:") || m.StartsWith("OPOZORILO:")));
            foreach (var l in locked) result.Messages.Add($"OPOZORILO: {l} je odprta v drugem programu – ni posodobljena.");
            return result;
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch (IOException) { }
        }
    }

    private static TextFile Keep(TextFile content, TextFile format) => new() { HasBom = format.HasBom, NewLine = format.NewLine, Lines = content.Lines };

    private static void CopyFile(string from, string to)
    {
        if (!File.Exists(from)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, overwrite: true);
    }

    private static void CopyTree(string from, string to, bool overwrite)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) { var t = Path.Combine(to, Path.GetFileName(f)); if (overwrite || !File.Exists(t)) File.Copy(f, t, overwrite); }
        foreach (var d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)), overwrite);
    }

    /// <summary>Mape, ki jih v projektu še ni (npr. Recipes\StationK nove postaje), se skopirajo cele; v Images manjkajoče datoteke.</summary>
    private static void CopyMissing(string newRoot, string projectRoot, string dir)
    {
        foreach (var d in Directory.GetDirectories(dir))
        {
            var rel = Path.GetRelativePath(newRoot, d);
            if (rel.StartsWith(ProjectGenerator.AvgDir, StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(projectRoot, rel);
            if (!Directory.Exists(target)) CopyTree(d, target, overwrite: false);
            else
            {
                if (rel.Equals("Images", StringComparison.OrdinalIgnoreCase)) CopyTree(d, target, overwrite: false);
                CopyMissing(newRoot, projectRoot, d);
            }
        }
    }
}
