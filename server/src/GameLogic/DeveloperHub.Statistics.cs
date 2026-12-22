// <copyright file="DeveloperHub.Statistics.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>The statistics report (<c>POST /api/stats</c>): totals only, sent every two days.</summary>
public static partial class DeveloperHub
{
    private static int _lastDelayMs = -1;

    /// <summary>Gets how long the last answered call to the hub took in this program (milliseconds), if there was one.</summary>
    public static int? LastDelayMs => Volatile.Read(ref _lastDelayMs) is >= 0 and var delay ? delay : null;

    /// <summary>
    /// Sends the statistics report. The computer, the folder, the version and the receipt of the linked hub account are
    /// added here; the licence file isn't, because it names the licensee.
    /// </summary>
    /// <param name="report">The report: <c>v</c>, <c>now</c> and <c>days</c>.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The hub's answer.</returns>
    public static async Task<HubStatisticsAnswer> SendStatisticsAsync(JsonObject report, HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        AddFolder(report);
        report["test"] = false;
        if (ReadState().HostAccountLink is { } link && IsHostLinkedToHub().IsLinked)
        {
            AddLink(report, link.Payload, link.Signature, link.KeyId);
        }

        var (ok, statusCode, node, _, _, _) = await PostWithStatusAndDateAsync("api/stats", report, client, withLicence: false).ConfigureAwait(false);
        var answer = node as JsonObject;
        var taken = ok && answer?["ok"] is JsonValue okValue && okValue.TryGetValue<bool>(out var isOk) && isOk;
        var accepted = new List<DateOnly>();
        if (taken && answer!["accepted"] is JsonArray days)
        {
            foreach (var day in days.OfType<JsonValue>())
            {
                if (day.TryGetValue<string>(out var text)
                    && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                {
                    accepted.Add(parsed);
                }
            }
        }

        var hours = answer is not null && TryGetPositiveInt(answer["statsHours"], out var statsHours) ? statsHours : (int?)null;
        return new HubStatisticsAnswer(taken, statusCode, accepted, answer is null ? null : ParseNextRetryUtc(answer), hours);
    }

    /// <summary>Adds the receipt of the linked hub account to a report.</summary>
    /// <param name="report">The report.</param>
    /// <param name="payload">The signed claims.</param>
    /// <param name="signature">The signature.</param>
    /// <param name="keyId">The key's id, if known.</param>
    internal static void AddLink(JsonObject report, string payload, string signature, string? keyId)
        => report["link"] = new JsonObject { ["payload"] = payload, ["signature"] = signature, ["keyId"] = keyId };
}
