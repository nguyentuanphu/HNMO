// <copyright file="WeeklyAdminGiftSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>One admin's line of the weekly gift summary (K4).</summary>
/// <param name="AdminName">The admin's login name.</param>
/// <param name="ItemsGiven">Items given (a gift code counts what players claimed).</param>
/// <param name="CoinsGiven">Coins given.</param>
/// <param name="Actions">How many audited gift actions.</param>
public sealed record WeeklyAdminGiftRow(string AdminName, long ItemsGiven, long CoinsGiven, int Actions);

/// <summary>
/// K4 dashboard: sums the <c>itemCount</c> and <c>coinCount</c> that every gift operation (K3) writes into its audit
/// arguments, per admin, over the last 7 days. It reads the whole period from the audit, not a page of it.
/// </summary>
public static class WeeklyAdminGiftSummary
{
    /// <summary>The period of the summary.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromDays(7);

    /// <summary>
    /// The operations summed: every K3 gift operation, except that a gift code counts its claims
    /// (<see cref="GiftCodeClaimAuditWriter.AuditOperation"/>), not its save. Saving a code gives nothing yet, and
    /// saving it again would count it twice.
    /// </summary>
    public static readonly IReadOnlyCollection<string> SummaryOperations =
        [.. AdminGiftAuthorityService.GiftOperations.Where(o => o != "gift_code_save"), GiftCodeClaimAuditWriter.AuditOperation];

    /// <summary>Builds the summary.</summary>
    /// <param name="audit">The audit repository.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows, the most generous admin first.</returns>
    public static async ValueTask<IReadOnlyList<WeeklyAdminGiftRow>> BuildAsync(IAdminAuditRepository audit, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audit);

        // The delegate's reservation row repeats the counts of the gift itself, so it isn't summed again.
        var entries = await audit.ReadSucceededSinceAsync(nowUtc - Period, SummaryOperations, cancellationToken).ConfigureAwait(false);
        var byAdmin = new Dictionary<string, (long Items, long Coins, int Actions)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var (items, coins) = entry.Operation == "cashshop_set_balance"
                ? (0, ReadIncrease(entry.ResultJson)) // only what the new balance added; a lower balance gives nothing
                : ReadCounts(entry.ArgumentsJson);
            if (items == 0 && coins == 0)
            {
                continue;
            }

            var admin = string.IsNullOrWhiteSpace(entry.PrincipalName) ? entry.PrincipalId : entry.PrincipalName;
            byAdmin.TryGetValue(admin, out var current);
            byAdmin[admin] = (current.Items + items, current.Coins + coins, current.Actions + 1);
        }

        return byAdmin
            .OrderByDescending(kv => kv.Value.Items + kv.Value.Coins)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new WeeklyAdminGiftRow(kv.Key, kv.Value.Items, kv.Value.Coins, kv.Value.Actions))
            .ToList();
    }

    /// <summary>Reads the coins a balance change added (its result's <c>amount</c>; 0 for a decrease or an older row without it).</summary>
    private static long ReadIncrease(string? resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson))
        {
            return 0;
        }

        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("amount", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt64(out var amount)
                ? Math.Max(0, amount)
                : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static (long Items, long Coins) ReadCounts(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (0, 0);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (0, 0);
            }

            return (Read(doc.RootElement, "itemCount"), Read(doc.RootElement, "coinCount"));
        }
        catch (JsonException)
        {
            return (0, 0);
        }

        static long Read(JsonElement root, string name)
            => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? Math.Max(0, number) : 0;
    }
}
