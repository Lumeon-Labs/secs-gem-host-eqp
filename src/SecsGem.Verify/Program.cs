using SecsGem.Scenarios;

// SECS/GEM 模擬器 — headless 場景驗證執行器。
// 對每個場景以真實 TCP loopback 拉起 EQP+Host，依序執行步驟並斷言，最後輸出 HTML 報告。
//
// 用法：
//   dotnet run --project src/SecsGem.Verify -- --scenarios <dir|file> --port 6000 --report docs/verify-report.html

var scenariosPath = "scenarios";
var basePort = 6000;
var reportPath = "docs/verify-report.html";

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--scenarios" when i + 1 < args.Length: scenariosPath = args[++i]; break;
        case "--port" when i + 1 < args.Length: basePort = int.Parse(args[++i]); break;
        case "--report" when i + 1 < args.Length: reportPath = args[++i]; break;
        case "-h" or "--help":
            Console.WriteLine("用法：--scenarios <dir|file> [--port 6000] [--report out.html]");
            return 0;
    }
}

List<(string Path, ScenarioFile Scenario)> scenarios;
try
{
    scenarios = Directory.Exists(scenariosPath)
        ? ScenarioLoader.LoadDirectory(scenariosPath)
        : new() { (scenariosPath, ScenarioLoader.Load(scenariosPath)) };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"載入場景失敗：{ex.Message}");
    return 2;
}

if (scenarios.Count == 0)
{
    Console.Error.WriteLine($"在 {scenariosPath} 找不到任何 *.json 場景");
    return 2;
}

Console.WriteLine($"載入 {scenarios.Count} 個場景（來源：{scenariosPath}）");
Console.WriteLine("以真實 TCP loopback 127.0.0.1 執行...\n");

var runner = new ScenarioRunner();
var results = new List<ScenarioResult>();
var port = basePort;

foreach (var (_, scenario) in scenarios)
{
    Console.Write($"  > {scenario.Name} (port {port}) ... ");
    var result = await runner.RunAsync(scenario, port++);
    results.Add(result);
    if (result.Ok)
        Console.WriteLine($"PASS ({result.ElapsedMs} ms, {result.Steps.Count} steps)");
    else
    {
        var why = result.Error ?? string.Join("; ", result.Steps.Where(s => !s.Ok).Select(s => $"#{s.Index} {s.Detail}"));
        Console.WriteLine($"FAIL - {why}");
    }
}

var html = ScenarioReport.Build(results, DateTime.Now);
var fullReport = Path.GetFullPath(reportPath);
Directory.CreateDirectory(Path.GetDirectoryName(fullReport)!);
File.WriteAllText(fullReport, html);

var passed = results.Count(r => r.Ok);
Console.WriteLine();
Console.WriteLine($"結果：{passed}/{results.Count} 場景通過");
Console.WriteLine($"報告：{fullReport}");
return passed == results.Count ? 0 : 1;
