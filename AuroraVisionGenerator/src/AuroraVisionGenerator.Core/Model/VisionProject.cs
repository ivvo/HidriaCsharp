using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuroraVisionGenerator.Core.Model;

/// <summary>Osnova za razrede modela, ki jih ureja okno (WPF vezave potrebujejo obvestila o spremembi).</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>Vhod generatorja (shranjen kot JSON): projekt, PLC in postaje z rezultati (AVG_SPEC.md, pogl. 2).</summary>
public sealed class VisionProject : ObservableObject
{
    private string _name = "Project Template";
    private StationThreading _threading = StationThreading.MultiThread;

    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>Niti postaj: MultiThread = vsaka postaja svoja nit StationKTask (privzeto); SingleThread = ena nit StationsTask kliče postaje po vrsti (primer Aurore "Two-camera application").</summary>
    public StationThreading Threading { get => _threading; set => Set(ref _threading, value); }
    public PlcSettings Plc { get; set; } = new();
    public ObservableCollection<StationModel> Stations { get; set; } = new();

    /// <summary>Identifikator postaje v kodi: Station1..N (odločitev 30. 11. 2026); prikazno ime je poljubno.</summary>
    public static string StationId(int index) => $"Station{index + 1}";

    /// <summary>Nova postaja z enim rezultatom in DB številkami po Hidria konvenciji za mesto k.</summary>
    public StationModel CreateStation()
    {
        var k = Stations.Count + 1;
        return new StationModel
        {
            DisplayName = $"Postaja {k}",
            WriteDb = 200 + 2 * k,
            ReadDb = 201 + 2 * k,
            Results = { new ResultModel { Name = "Rezultat 1", Unit = "mm", Decimals = 3, Lower = 0, Upper = 100 } },
        };
    }

    /// <summary>Dopolni privzete vrednosti po Hidria konvenciji (WRITE 200+2k, READ 201+2k).</summary>
    public void ApplyDefaults()
    {
        for (var i = 0; i < Stations.Count; i++)
        {
            var k = i + 1;
            var s = Stations[i];
            if (s.WriteDb <= 0) s.WriteDb = 200 + 2 * k;
            if (s.ReadDb <= 0) s.ReadDb = 201 + 2 * k;
            if (string.IsNullOrWhiteSpace(s.DisplayName)) s.DisplayName = $"Postaja {k}";
        }
    }

    /// <summary>Preveri vnos; vrne seznam napak (prazen = v redu).</summary>
    public List<string> Check()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Name)) errors.Add("Projekt nima imena.");
        if (Stations.Count == 0) errors.Add("Projekt nima nobene postaje.");
        if (!System.Net.IPAddress.TryParse(Plc.Ip, out _)) errors.Add($"PLC: IP naslov \"{Plc.Ip}\" ni veljaven.");
        for (var i = 0; i < Stations.Count; i++)
        {
            var s = Stations[i];
            var id = $"{StationId(i)} ({s.DisplayName})";
            if (string.IsNullOrWhiteSpace(s.DisplayName)) errors.Add($"{StationId(i)}: manjka prikazno ime.");
            if (s.Results.Count is < 1 or > 16) errors.Add($"{id}: število rezultatov mora biti 1..16 (je {s.Results.Count}).");
            for (var r = 0; r < s.Results.Count; r++)
            {
                var res = s.Results[r];
                if (string.IsNullOrWhiteSpace(res.Name)) errors.Add($"{id}: rezultat {r + 1} nima imena.");
                if (res.Lower > res.Upper) errors.Add($"{id}: rezultat {r + 1} ima spodnjo mejo večjo od zgornje.");
                if (res.Decimals is < 0 or > 6) errors.Add($"{id}: rezultat {r + 1} – decimalke morajo biti 0..6.");
            }
        }
        var dbs = Stations.SelectMany(s => new[] { s.WriteDb, s.ReadDb }).Append(Plc.HeartbeatDb).Where(d => d > 0).ToList();
        foreach (var dup in dbs.GroupBy(d => d).Where(g => g.Count() > 1))
            errors.Add($"DB{dup.Key} je uporabljen večkrat.");
        return errors;
    }

    /// <summary>Opozorila (generiranje vseeno steče), npr. GigE postaja brez naslova kamere – naslov se vpiše na HMI.</summary>
    public List<string> Warnings()
    {
        var warnings = new List<string>();
        for (var i = 0; i < Stations.Count; i++)
        {
            var s = Stations[i];
            if (s.AcquisitionMode == AcquisitionMode.Directory && string.IsNullOrWhiteSpace(s.ImageFolder))
                warnings.Add($"{StationId(i)} ({s.DisplayName}): mapa izvornih slik ni vpisana – izberi jo na HMI (Nastavitve → zavihek postaje → Shrani nastavitve); do takrat zajem iz mape ne dela.");
            if (s.AcquisitionMode == AcquisitionMode.GigECamera && string.IsNullOrWhiteSpace(s.CameraAddress))
                warnings.Add($"{StationId(i)} ({s.DisplayName}): naslov GigE kamere ni vpisan – vpiši ga na HMI (Nastavitve → zavihek postaje → Shrani nastavitve); do takrat postaja javlja napako kamere.");
        }
        return warnings;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static VisionProject FromJson(string json) => JsonSerializer.Deserialize<VisionProject>(json, JsonOptions)
        ?? throw new InvalidDataException("Prazen JSON projekta.");
    public void SaveJson(string path) => File.WriteAllText(path, ToJson());
    public static VisionProject LoadJson(string path) => FromJson(File.ReadAllText(path));
}

public sealed class PlcSettings : ObservableObject
{
    private string _ip = "192.168.0.10";
    private int _rack;
    private int _slot = 1;
    private int _heartbeatDb = 201;

    public string Ip { get => _ip; set => Set(ref _ip, value); }
    public int Rack { get => _rack; set => Set(ref _rack, value); }
    public int Slot { get => _slot; set => Set(ref _slot, value); }
    public int HeartbeatDb { get => _heartbeatDb; set => Set(ref _heartbeatDb, value); }
}

public enum AcquisitionMode { Directory, GigECamera }

/// <summary>Kako se postaje izvajajo: vsaka v svoji niti ali vse v eni niti po vrsti.</summary>
public enum StationThreading { MultiThread, SingleThread }

public sealed class StationModel : ObservableObject
{
    private string _displayName = "";
    private int _writeDb;
    private int _readDb;
    private AcquisitionMode _acquisitionMode = AcquisitionMode.Directory;
    private string _imageFolder = "";
    private string _cameraAddress = "";

    public string DisplayName { get => _displayName; set => Set(ref _displayName, value); }
    public int WriteDb { get => _writeDb; set => Set(ref _writeDb, value); }
    public int ReadDb { get => _readDb; set => Set(ref _readDb, value); }
    public AcquisitionMode AcquisitionMode { get => _acquisitionMode; set => Set(ref _acquisitionMode, value); }
    public string ImageFolder { get => _imageFolder; set => Set(ref _imageFolder, value); }
    public string CameraAddress { get => _cameraAddress; set => Set(ref _cameraAddress, value); }
    public ObservableCollection<ResultModel> Results { get; set; } = new();
}

public sealed class ResultModel : ObservableObject
{
    private string _name = "";
    private string _unit = "";
    private int _decimals = 3;
    private double _lower;
    private double _upper;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Unit { get => _unit; set => Set(ref _unit, value); }
    public int Decimals { get => _decimals; set => Set(ref _decimals, value); }
    public double Lower { get => _lower; set => Set(ref _lower, value); }
    public double Upper { get => _upper; set => Set(ref _upper, value); }
}
