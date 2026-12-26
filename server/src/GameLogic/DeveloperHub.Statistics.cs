// <copyright file="DeveloperHub.Statistics.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;

/// <summary>
/// The statistics report (<c>POST /api/statistics</c>): totals only, never names or addresses. One call carries every
/// season of the folder, and there is one call every two days, because each one costs the hub a function call.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>The hours between two reports while the hub hasn't said anything else.</summary>
    public const int StatisticsHours = 48;

    private const int StatisticsRetryHours = 6;

    /// <summary>Gets a value indicating whether a statistics report is due.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether it is due.</returns>
    public static bool IsStatisticsDue(DateTime nowUtc)
    {
        if (Url.Length == 0 || IsTestHost)
        {
            return false;
        }

        var state = ReadState();

        // A clock which was set back must not stop the reports for longer than one interval.
        return state.StatisticsNextUtc is not { } next || nowUtc >= next || next - nowUtc > TimeSpan.FromHours(StatisticsHours);
    }

    /// <summary>
    /// Sends the statistics report. The computer's id, the version and the proof that the report comes from this computer
    /// are added here. Without a proof nothing is sent: the hub would refuse it.
    /// </summary>
    /// <param name="report">The report without <c>machine</c>, <c>version</c> and proof.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The hub's answer.</returns>
    public static async Task<HubStatisticsAnswer> SendStatisticsAsync(JsonObject report, DateTime nowUtc, HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        var key = AutomaticErrorForwardingKey();
        if (ReadState().HostAccountLink is { } link && IsHostLinkedToHub().IsLinked)
        {
            report["receipt"] = new JsonObject { ["payload"] = link.Payload, ["signature"] = link.Signature };
        }

        if (key is null && !report.ContainsKey("receipt"))
        {
            ChangeState(s => s.StatisticsNextUtc = nowUtc.AddHours(StatisticsRetryHours));
            return new HubStatisticsAnswer(false, false, 0);
        }

        if (FolderCode.Length > 0)
        {
            // Two servers on one computer have numbers of their own.
            report["folder"] = FolderCode;
        }

        report["at"] = nowUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var (ok, statusCode, answer, _, _, _) = await PostWithStatusAndDateAsync("api/statistics", report, client, key, totalsOnly: true).ConfigureAwait(false);

        // No connection: again in some hours. A refusal wouldn't change within hours, so it waits like a taken report.
        var next = nowUtc.AddHours(statusCode == 0 ? StatisticsRetryHours : StatisticsHours);
        if (ok && answer?["nextUtc"] is JsonValue value && value.TryGetValue<string>(out var text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var asked)
            && asked.UtcDateTime > nowUtc.AddHours(1) && asked.UtcDateTime <= nowUtc.AddHours(StatisticsHours))
        {
            next = asked.UtcDateTime;
        }

        ChangeState(s =>
        {
            s.StatisticsNextUtc = next;
            if (ok)
            {
                s.LastStatisticsUtc = nowUtc;
            }
        });
        return new HubStatisticsAnswer(true, ok, statusCode);
    }
}
