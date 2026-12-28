// <copyright file="DeveloperHub.TestBots.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;

/// <summary>
/// Sends one summary report (<c>POST /api/test-bots</c>) when a developer test-bot run finishes.
/// Never polls while running, never sends without <see cref="BotTestPermission.FeatureId"/>, and never
/// includes character/player names, addresses, or passwords.
/// </summary>
public static partial class DeveloperHub
{
    private const int MaxTestBotFindings = 50;
    private const int MaxTestBotMessageLength = 200;
    private const int MaxTestBotClassLength = 40;
    private const int MaxTestBotDurationSeconds = 864_000;

    private static readonly Regex UrlPattern = new(@"https?://\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IpPattern = new(@"\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.Compiled);
    private static readonly Regex WindowsPathPattern = new(@"(?:[A-Za-z]:[\\/]|\\\\[^\s\\/]+[\\/])\S+", RegexOptions.Compiled);
    private static readonly Regex PosixPathPattern = new(@"(?<![\w:/])/(?:[^\s/]+/)+[^\s/]*", RegexOptions.Compiled);
    private static readonly Regex SecretPattern = new(@"\b(password|passwd|pwd|secret|token)\s*[:=]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Builds the sanitized <c>POST /api/test-bots</c> payload for a finished <see cref="BotTestRun"/>.
    /// </summary>
    /// <param name="run">The finished run.</param>
    /// <param name="runId">The unique run identifier.</param>
    /// <param name="endedAtUtc">The UTC completion timestamp.</param>
    /// <param name="season">Optional season override (defaults to <see cref="HnmoSeasonInstance.Current"/>).</param>
    /// <returns>The JSON payload without <c>machine</c>, <c>version</c>, or proof.</returns>
    public static JsonObject BuildTestBotRunReport(BotTestRun run, string runId, DateTime endedAtUtc, string? season = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);

        var safeRunId = SanitizeRunId(runId);
        var resolvedSeason = string.IsNullOrWhiteSpace(season) ? HnmoSeasonInstance.Current : season.Trim();
        var mode = ResolveTestBotMode(run.Settings);
        var characterClass = run.Bots
            .Select(b => b.ClassName)
            .FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?
            .Trim() ?? "Unknown";
        if (characterClass.Length > MaxTestBotClassLength)
        {
            characterClass = characterClass[..MaxTestBotClassLength];
        }

        var levelReached = run.Bots
            .Select(b => b.Latest?.Level ?? 0)
            .DefaultIfEmpty(run.Settings.Level)
            .Max();
        levelReached = Math.Clamp(levelReached, 0, 1000);

        var durationSeconds = Math.Clamp((int)Math.Round(run.Elapsed.TotalSeconds), 0, MaxTestBotDurationSeconds);

        var botIdentifiers = run.Bots
            .SelectMany(b => new[] { b.CharacterName, b.LoginName })
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(n => n.Length)
            .ToArray();

        var findings = new JsonArray();
        foreach (var problem in run.Problems.Take(MaxTestBotFindings))
        {
            var message = SanitizeFindingMessage(problem.Text, botIdentifiers);
            if (string.IsNullOrWhiteSpace(message))
            {
                message = SanitizeFindingMessage(problem.Source, botIdentifiers);
            }

            if (string.IsNullOrWhiteSpace(message))
            {
                message = "Test bot finding";
            }

            var firstAt = (run.StartedAtUtc + problem.FirstAfter).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            var lastAt = (run.StartedAtUtc + problem.LastAfter).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            findings.Add(new JsonObject
            {
                ["message"] = message,
                ["count"] = Math.Clamp(problem.Count, 1, 1_000_000),
                ["firstAt"] = firstAt,
                ["lastAt"] = lastAt,
            });
        }

        return new JsonObject
        {
            ["runId"] = safeRunId,
            ["season"] = resolvedSeason,
            ["mode"] = mode,
            ["characterClass"] = characterClass,
            ["levelReached"] = levelReached,
            ["durationSeconds"] = durationSeconds,
            ["at"] = endedAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["findings"] = findings,
        };
    }

    /// <summary>
    /// Sends one report for a finished <see cref="BotTestRun"/> when <see cref="BotTestPermission.FeatureId"/>
    /// is granted for this host and a hub proof is available.
    /// </summary>
    /// <param name="run">The finished run.</param>
    /// <param name="endedAtUtc">The UTC completion timestamp.</param>
    /// <param name="runId">Optional run identifier; generated when omitted.</param>
    /// <param name="isGranted">Optional permission check override for tests.</param>
    /// <param name="client">Optional HTTP client for tests.</param>
    /// <returns><c>true</c> if the hub accepted the report; otherwise <c>false</c>.</returns>
    public static async Task<bool> SendTestBotRunAsync(
        BotTestRun run,
        DateTime endedAtUtc,
        string? runId = null,
        Func<bool>? isGranted = null,
        HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (Url.Length == 0 || !(isGranted ?? (() => BotTestPermission.IsGranted()))())
        {
            return false;
        }

        var key = AutomaticErrorForwardingKey();
        var report = BuildTestBotRunReport(
            run,
            runId ?? $"{run.StartedAtUtc:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..32],
            endedAtUtc);

        if (ReadState().HostAccountLink is { } link && IsHostLinkedToHub().IsLinked)
        {
            report["receipt"] = new JsonObject { ["payload"] = link.Payload, ["signature"] = link.Signature };
        }

        if (key is null && !report.ContainsKey("receipt"))
        {
            return false;
        }

        if (FolderCode.Length > 0)
        {
            report["folder"] = FolderCode;
        }

        var (ok, _, _, _, _, _) = await PostWithStatusAndDateAsync("api/test-bots", report, client, key, totalsOnly: true).ConfigureAwait(false);
        return ok;
    }

    private static string ResolveTestBotMode(BotTestSettings settings)
    {
        if (settings.IsPairRun)
        {
            return "pairs";
        }

        if (settings.IsEventRun)
        {
            return "events";
        }

        if (settings.IsLevelRun)
        {
            return "levels";
        }

        return settings.IsBigRun ? "big" : "levelling";
    }

    private static string SanitizeRunId(string runId)
    {
        var chars = runId.Trim()
            .Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            .Take(64)
            .ToArray();
        return chars.Length > 0 ? new string(chars) : Guid.NewGuid().ToString("N");
    }

    private static string SanitizeFindingMessage(string? text, string[] botIdentifiers)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = text.Trim();
        foreach (var identifier in botIdentifiers)
        {
            cleaned = cleaned.Replace(identifier, "[bot]", StringComparison.OrdinalIgnoreCase);
        }

        cleaned = UrlPattern.Replace(cleaned, "[url]");
        cleaned = IpPattern.Replace(cleaned, "[ip]");
        cleaned = EmailPattern.Replace(cleaned, "[email]");
        cleaned = WindowsPathPattern.Replace(cleaned, "[path]");
        cleaned = PosixPathPattern.Replace(cleaned, "[path]");
        cleaned = SecretPattern.Replace(cleaned, "$1=[redacted]");
        cleaned = cleaned.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();

        return cleaned.Length > MaxTestBotMessageLength
            ? cleaned[..MaxTestBotMessageLength]
            : cleaned;
    }
}
