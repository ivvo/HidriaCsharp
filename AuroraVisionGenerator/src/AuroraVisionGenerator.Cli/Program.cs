using AuroraVisionGenerator.Core.Generation;
using AuroraVisionGenerator.Core.Model;

// AVG ukazna vrstica: generiranje Aurora projekta iz opisa (JSON).
//   AuroraVisionGenerator.Cli <projekt.avg.json> <izhodna mapa>
//   AuroraVisionGenerator.Cli --primer <datoteka.avg.json>   (zapiše primer opisa z dvema postajama)
Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.Length == 2 && args[0] == "--primer")
{
    var p = new VisionProject { Name = "Primer stroj" };
    for (var i = 0; i < 2; i++)
    {
        var s = p.CreateStation();
        s.Results.Clear();
        s.Results.Add(new ResultModel { Name = "Razdalja", Unit = "mm", Decimals = 3, Lower = 0, Upper = 300 });
        s.Results.Add(new ResultModel { Name = "Kot", Unit = "°", Decimals = 2, Lower = 0, Upper = 180 });
        p.Stations.Add(s);
    }
    p.Stations[1].DisplayName = "Luknja";
    p.SaveJson(args[1]);
    Console.WriteLine($"Primer zapisan: {Path.GetFullPath(args[1])}");
    return 0;
}
if (args.Length != 2)
{
    Console.WriteLine("Uporaba:\n  AuroraVisionGenerator.Cli <projekt.avg.json> <izhodna mapa>\n  AuroraVisionGenerator.Cli --primer <datoteka.avg.json>");
    return 2;
}
try
{
    var model = VisionProject.LoadJson(args[0]);
    var result = ProjectGenerator.Generate(model, args[1]);
    foreach (var m in result.Messages) Console.WriteLine(m);
    foreach (var i in result.Issues) Console.WriteLine(i);
    Console.WriteLine(result.HasErrors ? "Statična preverba: NAPAKE (glej zgoraj)." : "Statična preverba: brez napak. Končna potrditev: odpri .avproj v Aurori in preveri Program Issues.");
    return result.HasErrors ? 1 : 0;
}
catch (Exception ex)
{
    Console.WriteLine("NAPAKA: " + ex.Message);
    return 1;
}
