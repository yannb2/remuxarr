using System.Text.Json.Serialization;

namespace Muxarr.Core.Api.Models;

// GET /api/v3/moviefile/{id} or /api/v3/episodefile/{id}: the names the custom formats read for one
// file and the formats it has now (the arr works them out on each read).
public class ArrFileDetails
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("relativePath")]
    public string? RelativePath { get; set; }

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("sceneName")]
    public string? SceneName { get; set; }

    [JsonPropertyName("originalFilePath")]
    public string? OriginalFilePath { get; set; }

    [JsonPropertyName("customFormats")]
    public List<ArrCustomFormat>? CustomFormats { get; set; }

    // What the custom formats read as the release title: the scene name, else the file name at import.
    public string ReleaseTitle =>
        new[] { SceneName, OriginalFilePath, RelativePath, Path }.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    // The current file name; title custom formats read it too.
    public string FileName
    {
        get
        {
            var path = (RelativePath ?? Path ?? "").Replace('\\', '/');
            return path[(path.LastIndexOf('/') + 1)..];
        }
    }

    public List<string> FormatNames => CustomFormats?.Select(f => f.Name).ToList() ?? [];
}

public class ArrCustomFormat
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}
