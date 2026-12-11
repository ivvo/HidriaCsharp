using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using AuroraVisionGenerator.Core.Model;
using Microsoft.Win32;

namespace AuroraVisionGenerator.Wpf;

public partial class MainWindow : Window
{
    private const string FileFilter = "AVG projekt (*.avg.json)|*.avg.json|JSON (*.json)|*.json|Vse datoteke (*.*)|*.*";

    private VisionProject _project = null!;
    private string? _path;
    private string _savedJson = "";

    public MainWindow()
    {
        InitializeComponent();
        SetProject(CreateDefaultProject(), null);
    }

    /// <summary>Nov projekt = predloga: ena postaja z dvema rezultatoma (razdalja, kot).</summary>
    private static VisionProject CreateDefaultProject()
    {
        var p = new VisionProject();
        var s = p.CreateStation();
        s.Results.Clear();
        s.Results.Add(new ResultModel { Name = "Razdalja", Unit = "mm", Decimals = 3, Lower = 0, Upper = 300 });
        s.Results.Add(new ResultModel { Name = "Kot", Unit = "°", Decimals = 2, Lower = 0, Upper = 180 });
        p.Stations.Add(s);
        return p;
    }

    private void SetProject(VisionProject project, string? path)
    {
        project.ApplyDefaults();
        _project = project;
        _path = path;
        _savedJson = project.ToJson();
        DataContext = _project;
        StationsList.SelectedIndex = _project.Stations.Count > 0 ? 0 : -1;
        UpdateTitle();
        MessagesList.Items.Clear();
    }

    private bool IsDirty => _project.ToJson() != _savedJson;

    private void UpdateTitle() => FileText.Text = _path ?? "(nov projekt – ni shranjen)";

    private void Info(string message) => MessagesList.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}  {message}");

    private bool ConfirmDiscard()
    {
        if (!IsDirty) return true;
        var r = MessageBox.Show(this, "Projekt ima neshranjene spremembe. Jih shranim?", "AVG", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) return false;
        return r == MessageBoxResult.No || SaveProject(_path);
    }

    private bool SaveProject(string? path)
    {
        CommitEdits();
        if (path == null)
        {
            var dlg = new SaveFileDialog { Filter = FileFilter, FileName = MakeFileName(_project.Name) };
            if (dlg.ShowDialog(this) != true) return false;
            path = dlg.FileName;
        }
        try
        {
            _project.SaveJson(path);
            _path = path;
            _savedJson = _project.ToJson();
            UpdateTitle();
            Info($"Shranjeno: {path}");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Shranjevanje ni uspelo", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private static string MakeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return (clean.Length == 0 ? "Projekt" : clean) + ".avg.json";
    }

    /// <summary>Zaključi urejanje celice v tabeli rezultatov, da gre vrednost v model pred shranjevanjem.</summary>
    private void CommitEdits()
    {
        ResultsGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
    }

    // ---------- orodna vrstica ----------
    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmDiscard()) { SetProject(CreateDefaultProject(), null); Info("Nov projekt (1 postaja, 2 rezultata kot v predlogi)."); }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = FileFilter };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            SetProject(VisionProject.LoadJson(dlg.FileName), dlg.FileName);
            Info($"Odprto: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Odpiranje ni uspelo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveProject(_path);
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveProject(null);

    private void Check_Click(object sender, RoutedEventArgs e)
    {
        CommitEdits();
        var errors = _project.Check();
        var warnings = _project.Warnings();
        if (errors.Count == 0) { foreach (var w in Enumerable.Reverse(warnings)) Info("OPOZORILO: " + w); Info($"Preverba: ni napak ({_project.Stations.Count} postaj, {_project.Stations.Sum(s => s.Results.Count)} rezultatov)."); return; }
        foreach (var w in Enumerable.Reverse(warnings)) Info("OPOZORILO: " + w);
        foreach (var err in Enumerable.Reverse(errors)) Info("NAPAKA: " + err);
        Info($"Preverba: {errors.Count} napak.");
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        CommitEdits();
        var errors = _project.Check();
        if (errors.Count > 0) { Check_Click(sender, e); return; }
        var dlg = new OpenFolderDialog { Title = "Mapa, v kateri naj nastane projekt (ustvari se podmapa z imenom projekta)" };
        if (dlg.ShowDialog(this) != true) return;
        var outDir = Path.Combine(dlg.FolderName, Core.Generation.ProjectGenerator.SafeFileName(_project.Name));
        if (Directory.Exists(outDir) && Directory.GetFiles(outDir, "*.avproj").Length > 0 &&
            MessageBox.Show(this, $"V mapi {outDir} že obstaja projekt. Koda in HMI se prepišeta – ročne spremembe (algoritem …) se IZGUBIJO (nastavitve in recepti ostanejo).\n\nZa ohranitev ročnih sprememb izberi Ne in uporabi »Posodobi projekt …«.\n\nPrepišem?", "AVG",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var r = Core.Generation.ProjectGenerator.Generate(_project, outDir);
            foreach (var i in r.Issues) Info(i.ToString());
            foreach (var m in r.Messages) Info(m);
            Info(r.HasErrors ? "Generiranje: statična preverba je našla napake (glej zgoraj)." : "Generiranje uspelo – odpri .avproj v Aurori in preveri Program Issues.");
            if (!r.HasErrors && MessageBox.Show(this, $"Projekt je ustvarjen:\n{r.ProjectFile}\n\nOdprem mapo?", "AVG", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start("explorer.exe", r.OutputDirectory);
        }
        catch (Exception ex)
        {
            Info("NAPAKA pri generiranju: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Generiranje ni uspelo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        CommitEdits();
        var errors = _project.Check();
        if (errors.Count > 0) { Check_Click(sender, e); return; }
        var dlg = new OpenFolderDialog { Title = "Mapa obstoječega generiranega projekta (v njej je .avproj)" };
        if (dlg.ShowDialog(this) != true) return;
        var dir = dlg.FolderName;
        try
        {
            var name = Core.Generation.ProjectUpdater.ProjectName(dir);
            VisionProject? legacy = null;
            int oldCount;
            if (Core.Generation.ProjectUpdater.HasStoredModel(dir)) oldCount = Core.Generation.ProjectUpdater.LoadStoredModel(dir).Stations.Count;
            else
            {
                MessageBox.Show(this, "Projekt je bil generiran pred fazo 5 in nima shranjenega opisa (.avg\\model.avg.json).\n\n" +
                    "Izberi opis (.avg.json), iz katerega je bil projekt generiran – iz njega se ugotovi, kaj si v Aurori spremenil ročno.",
                    "Posodobi projekt", MessageBoxButton.OK, MessageBoxImage.Information);
                var od = new OpenFileDialog { Filter = FileFilter, Title = "Opis, iz katerega je bil projekt generiran" };
                if (od.ShowDialog(this) != true) return;
                legacy = VisionProject.LoadJson(od.FileName);
                oldCount = legacy.Stations.Count;
            }
            if (MessageBox.Show(this,
                    $"Posodobim projekt {name}?\n\nPostaj: {oldCount} → {_project.Stations.Count}\n\n" +
                    "Ročne spremembe (algoritem, globali, HMI) se ohranijo. Pred tem se naredi varnostna kopija v .avg\\backup_…\n" +
                    "Projekt naj bo v Aurori zaprt.", "Posodobi projekt", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            var r = Core.Generation.ProjectUpdater.Update(dir, _project, legacy);
            foreach (var i in r.Issues) Info(i.ToString());
            foreach (var c in r.Conflicts) Info("KONFLIKT: " + c);
            foreach (var n in r.Notes) Info("  " + n);
            foreach (var m in r.Messages) Info(m);
            var summary = r.HasErrors ? "Posodobitev: statična preverba je našla napake (glej zgoraj) – po potrebi obnovi iz varnostne kopije."
                : r.Conflicts.Count > 0 ? $"Posodobitev: {r.Conflicts.Count} konfliktov – tam je ostala tvoja različica; preveri jih in Program Issues v Aurori."
                : "Posodobitev uspela brez konfliktov – odpri .avproj v Aurori in preveri Program Issues.";
            Info(summary);
            if (MessageBox.Show(this, summary + $"\n\nVarnostna kopija: {r.BackupDirectory}\n\nOdprem mapo projekta?", "Posodobi projekt", MessageBoxButton.YesNo,
                    r.HasErrors || r.Conflicts.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start("explorer.exe", dir);
        }
        catch (Exception ex)
        {
            Info("NAPAKA pri posodobitvi: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Posodobitev ni uspela", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        CommitEdits();
        if (!ConfirmDiscard()) e.Cancel = true;
    }

    // ---------- postaje ----------
    private StationModel? SelectedStation => StationsList.SelectedItem as StationModel;

    private void AddStation_Click(object sender, RoutedEventArgs e)
    {
        var s = _project.CreateStation();
        _project.Stations.Add(s);
        StationsList.SelectedItem = s;
        Info($"Dodana {VisionProject.StationId(_project.Stations.Count - 1)} (WRITE DB{s.WriteDb} / READ DB{s.ReadDb}).");
    }

    private void RemoveStation_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is not { } s) return;
        if (_project.Stations.Count == 1) { Info("Projekt mora imeti vsaj eno postajo."); return; }
        if (MessageBox.Show(this, $"Odstranim postajo \"{s.DisplayName}\"?", "AVG", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var i = _project.Stations.IndexOf(s);
        _project.Stations.RemoveAt(i);
        StationsList.SelectedIndex = Math.Min(i, _project.Stations.Count - 1);
        Info("Postaja odstranjena. Postaje za njo so dobile nove oznake StationN; DB številke preveri (gumb »DB po pravilu«).");
    }

    private void StationUp_Click(object sender, RoutedEventArgs e) => Move(_project.Stations, SelectedStation, -1, x => StationsList.SelectedItem = x);
    private void StationDown_Click(object sender, RoutedEventArgs e) => Move(_project.Stations, SelectedStation, +1, x => StationsList.SelectedItem = x);

    private void RenumberDb_Click(object sender, RoutedEventArgs e)
    {
        for (var i = 0; i < _project.Stations.Count; i++)
        {
            _project.Stations[i].WriteDb = 200 + 2 * (i + 1);
            _project.Stations[i].ReadDb = 201 + 2 * (i + 1);
        }
        Info("DB številke nastavljene po pravilu WRITE 200+2k / READ 201+2k.");
    }

    private void BrowseImageFolder_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is not { } s) return;
        var dlg = new OpenFolderDialog { Title = "Mapa izvornih slik" };
        if (Directory.Exists(s.ImageFolder)) dlg.InitialDirectory = s.ImageFolder;
        if (dlg.ShowDialog(this) == true) s.ImageFolder = dlg.FolderName;
    }

    // ---------- rezultati ----------
    private ResultModel? SelectedResult => ResultsGrid.SelectedItem as ResultModel;

    private void AddResult_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is not { } s) return;
        if (s.Results.Count >= 16) { Info("Postaja ima lahko največ 16 rezultatov."); return; }
        var r = new ResultModel { Name = $"Rezultat {s.Results.Count + 1}", Unit = "mm", Decimals = 3, Lower = 0, Upper = 100 };
        s.Results.Add(r);
        ResultsGrid.SelectedItem = r;
    }

    private void RemoveResult_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedStation is not { } s || SelectedResult is not { } r) return;
        if (s.Results.Count == 1) { Info("Postaja mora imeti vsaj en rezultat."); return; }
        CommitEdits();
        s.Results.Remove(r);
    }

    private void ResultUp_Click(object sender, RoutedEventArgs e) { CommitEdits(); Move(SelectedStation?.Results, SelectedResult, -1, x => ResultsGrid.SelectedItem = x); }
    private void ResultDown_Click(object sender, RoutedEventArgs e) { CommitEdits(); Move(SelectedStation?.Results, SelectedResult, +1, x => ResultsGrid.SelectedItem = x); }

    private static void Move<T>(ObservableCollection<T>? list, T? item, int delta, Action<T> reselect) where T : class
    {
        if (list == null || item == null) return;
        var i = list.IndexOf(item);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return;
        list.Move(i, j);
        reselect(item);
    }
}

/// <summary>Indeks vrstice (AlternationIndex) → Station1..N.</summary>
public sealed class IndexToStationIdConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int i ? VisionProject.StationId(i) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Indeks vrstice → zaporedna številka 1..N.</summary>
public sealed class IndexToNumberConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int i ? (i + 1).ToString() : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Indeks rezultata → odmik v WRITE DB (DBD 4 + 4·k).</summary>
public sealed class IndexToOffsetConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int i ? $"DBD{4 + 4 * i}" : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
