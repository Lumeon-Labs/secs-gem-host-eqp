using System.Text.Json;

namespace SecsGem.Scenarios;

public static class ScenarioLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static ScenarioFile Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ScenarioFile>(json, Options)
               ?? throw new InvalidDataException($"無法解析場景：{path}");
    }

    /// <summary>載入目錄下所有 *.json 場景（依檔名排序）。</summary>
    public static List<(string Path, ScenarioFile Scenario)> LoadDirectory(string dir) =>
        Directory.GetFiles(dir, "*.json")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => (p, Load(p)))
            .ToList();
}
