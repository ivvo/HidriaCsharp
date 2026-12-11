using AuroraVisionGenerator.Core.Model;

namespace AuroraVisionGenerator.Tests;

public class ModelTests
{
    private static VisionProject Sample() => new()
    {
        Name = "Test stroj",
        Stations =
        {
            new StationModel { DisplayName = "Luknja", Results = { new ResultModel { Name = "Razdalja", Unit = "mm", Lower = 0, Upper = 300 }, new ResultModel { Name = "Kot", Unit = "°", Decimals = 2, Upper = 180 } } },
            new StationModel { Results = { new ResultModel { Name = "Premer", Unit = "mm", Lower = 9.9, Upper = 10.1 } } },
        },
    };

    [Fact]
    public void Defaults_FollowHidriaDbConvention()
    {
        var p = Sample();
        p.ApplyDefaults();
        Assert.Equal((202, 203), (p.Stations[0].WriteDb, p.Stations[0].ReadDb));
        Assert.Equal((204, 205), (p.Stations[1].WriteDb, p.Stations[1].ReadDb));
        Assert.Equal("Postaja 2", p.Stations[1].DisplayName);
        Assert.Equal("Station2", VisionProject.StationId(1));
        Assert.Empty(p.Check());
    }

    [Fact]
    public void Json_RoundTrip()
    {
        var p = Sample();
        p.ApplyDefaults();
        var back = VisionProject.FromJson(p.ToJson());
        Assert.Equal(p.ToJson(), back.ToJson());
        Assert.Contains("\"AcquisitionMode\": \"Directory\"", p.ToJson());
    }

    [Fact]
    public void Check_ReportsInvalidInput()
    {
        var p = Sample();
        p.ApplyDefaults();
        p.Stations[1].WriteDb = 202;
        p.Stations[0].Results[0].Lower = 500;
        p.Stations[1].Results.Clear();
        var errors = p.Check();
        Assert.Contains(errors, e => e.Contains("DB202"));
        Assert.Contains(errors, e => e.Contains("spodnjo mejo"));
        Assert.Contains(errors, e => e.Contains("1..16"));
    }
    [Fact]
    public void GigEWithoutAddress_IsWarningNotError()
    {
        var p = Sample();
        p.ApplyDefaults();
        p.Stations[0].AcquisitionMode = AcquisitionMode.GigECamera;
        p.Stations[0].CameraAddress = "";
        Assert.Empty(p.Check());
        Assert.Contains(p.Warnings(), w => w.Contains("naslov GigE kamere"));
        p.Stations[0].CameraAddress = "192.168.0.36";
        Assert.DoesNotContain(p.Warnings(), w => w.Contains("naslov GigE kamere"));
    }
}
