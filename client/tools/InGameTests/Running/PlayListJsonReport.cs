using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MuMain.Tools.InGameTests.Running;

/// <summary>Step outcome status matching the shared i458 web/desktop report contract.</summary>
internal enum PlayListStepStatus
{
    Passed,
    Failed,
    Skipped,
}

/// <summary>One step in <c>classes[].steps[]</c>.</summary>
internal sealed record PlayListStepReport(
    int Number,
    string Part,
    PlayListStepStatus Status,
    string? Reason,
    long DurationMs,
    ServerCheckResult? ServerCheck,
    string? Screenshot);

/// <summary>Per-class/realm step list in <c>classes[]</c>.</summary>
internal sealed record PlayListClassReport(
    string Realm,
    string ClassName,
    IReadOnlyList<PlayListStepReport> Steps);

/// <summary>One finding entry in <c>findings[]</c> (local report includes <c>screenshot</c> and <c>consoleErrors</c>).</summary>
internal sealed record PlayListFinding(
    string Message,
    int Count,
    DateTimeOffset FirstAt,
    DateTimeOffset LastAt,
    string? Screenshot,
    IReadOnlyList<string> ConsoleErrors);

/// <summary>Bilingual EN/VI summary.</summary>
internal sealed record PlayListSummary(string En, string Vi);

/// <summary>Root JSON report object matching AF's #1295 / i458 report shape.</summary>
internal sealed record PlayListReportDocument(
    string RunId,
    string Season,
    string Mode,
    string? Version,
    string? Commit,
    string CharacterClass,
    int LevelReached,
    double DurationSeconds,
    DateTimeOffset At,
    IReadOnlyList<PlayListFinding> Findings,
    PlayListSummary Summary,
    IReadOnlyList<PlayListClassReport> Classes);

/// <summary>Writes the unified desktop play-list JSON report, Hub-safe subset, and EN/VI summary text file.</summary>
internal static class PlayListJsonReport
{
    private const int MaxFindingMessageLength = 200;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Sanitizes a finding message (strips IP/URL patterns and caps to 200 chars for Hub #1295).</summary>
    public static string SanitizeMessage(string raw)
    {
        var scrubbed = Regex.Replace(raw ?? string.Empty, @"https?://\S+|\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b", "<redacted>");
        scrubbed = scrubbed.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return scrubbed.Length <= MaxFindingMessageLength ? scrubbed : scrubbed[..MaxFindingMessageLength];
    }

    /// <summary>Builds the Hub-safe #1295 subset (omits local <c>screenshot</c> and <c>consoleErrors</c>).</summary>
    public static object BuildHubReport(PlayListReportDocument document) => new
    {
        runId = document.RunId,
        season = document.Season,
        mode = document.Mode,
        version = document.Version,
        commit = document.Commit,
        characterClass = document.CharacterClass,
        levelReached = document.LevelReached,
        durationSeconds = document.DurationSeconds,
        at = document.At,
        findings = document.Findings.Select(f => new
        {
            message = f.Message,
            count = f.Count,
            firstAt = f.FirstAt,
            lastAt = f.LastAt,
        }).ToList(),
        summary = document.Summary,
    };

    /// <summary>Writes <c>desktop-play-list-report.json</c> and <c>desktop-play-list-summary.txt</c> into <paramref name="outputFolder"/>.</summary>
    public static string Write(string outputFolder, PlayListReportDocument document)
    {
        Directory.CreateDirectory(outputFolder);
        var jsonPath = Path.Combine(outputFolder, "desktop-play-list-report.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(document, SerializerOptions));

        var txtPath = Path.Combine(outputFolder, "desktop-play-list-summary.txt");
        File.WriteAllText(txtPath, $"{document.Summary.En}{Environment.NewLine}{document.Summary.Vi}{Environment.NewLine}");
        return jsonPath;
    }
}
