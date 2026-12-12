// <copyright file="WeeklyAdminGiftSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Whether the weekly gift summary could be read.</summary>
public enum WeeklyGiftSummaryStatus
{
    /// <summary>Read; there are gifts.</summary>
    Ok,

    /// <summary>Read; no gift in the period.</summary>
    NoGifts,

    /// <summary>The audit couldn't be read: nothing shown is a trustworthy zero.</summary>
    Unavailable,
}

/// <summary>One admin's line of the weekly gift summary (K4). Every currency stays apart.</summary>
/// <param name="AdminName">The admin's login name (the issuer the row names).</param>
/// <param name="Items">Item pieces.</param>
/// <param name="CoinsByType">Coins per coin type (<c>?</c> when the row doesn't say which).</param>
/// <param name="Zen">Zen.</param>
/// <param name="Actions">How many audited gift actions.</param>
/// <param name="UnknownAmounts">Rows whose amounts are missing or unreadable, so the totals may be low.</param>
public sealed record WeeklyAdminGiftLine(string AdminName, long Items, IReadOnlyDictionary<string, long> CoinsByType, long Zen, int Actions, int UnknownAmounts);

/// <summary>The weekly gift summary (K4).</summary>
/// <param name="Status">Whether it could be read.</param>
/// <param name="FromUtc">The start of the rolling window (UTC).</param>
/// <param name="ToUtc">The end of the window (UTC).</param>
/// <param name="Delivered">Gifts that reached their recipients, per admin.</param>
/// <param name="Obligations">Gifts promised but not delivered yet (Gift Box letters sent, gift codes saved), per admin.</param>
public sealed record WeeklyAdminGiftReport(WeeklyGiftSummaryStatus Status, DateTime FromUtc, DateTime ToUtc, IReadOnlyList<WeeklyAdminGiftLine> Delivered, IReadOnlyList<WeeklyAdminGiftLine> Obligations)
{
    /// <summary>Gets a report for an audit that couldn't be read.</summary>
    /// <param name="fromUtc">The window start.</param>
    /// <param name="toUtc">The window end.</param>
    /// <returns>The report.</returns>
    public static WeeklyAdminGiftReport Unavailable(DateTime fromUtc, DateTime toUtc) => new(WeeklyGiftSummaryStatus.Unavailable, fromUtc, toUtc, [], []);
}

/// <summary>
/// K4 dashboard: the gifts of the last 7 days (a rolling UTC window) per admin, read through
/// <see cref="GiftAuditContract"/> from every succeeded audit row of the period (no page limit). Delivered gifts and
/// obligations (Gift Box letters, gift codes) are kept apart, and so is every currency. A gift code counts its claims as
/// delivered; its save is an obligation, the latest save of each code only. A delegate's reservation row isn't counted
/// (it repeats the gift).
/// </summary>
public static class WeeklyAdminGiftSummary
{
    /// <summary>The period of the summary.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromDays(7);

    /// <summary>The operations read.</summary>
    public static readonly IReadOnlyCollection<string> SummaryOperations = [.. GiftAuditContract.Operations.Where(o => o != GiftAuditContract.Reservation)];

    /// <summary>Builds the summary. Throws when the audit can't be read; see <see cref="TryBuildAsync"/>.</summary>
    /// <param name="audit">The audit repository.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async ValueTask<WeeklyAdminGiftReport> BuildAsync(IAdminAuditRepository audit, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        var from = nowUtc - Period;
        var entries = await audit.ReadSucceededSinceAsync(from, SummaryOperations, cancellationToken).ConfigureAwait(false);
        var delivered = new Dictionary<string, Totals>(StringComparer.OrdinalIgnoreCase);
        var obligations = new Dictionary<string, Totals>(StringComparer.OrdinalIgnoreCase);

        // A gift code saved again replaces what it promised: only its latest save in the window counts.
        var latestCodeSaves = entries
            .Where(e => e.Operation == GiftAuditContract.GiftCodeSave && e.StartedAt <= nowUtc)
            .GroupBy(e => CodeKey(e))
            .Select(g => g.OrderByDescending(e => e.StartedAt).First().Id)
            .ToHashSet();

        foreach (var entry in entries.Where(e => e.StartedAt >= from && e.StartedAt <= nowUtc))
        {
            if (entry.Operation == GiftAuditContract.GiftCodeSave && !latestCodeSaves.Contains(entry.Id))
            {
                continue;
            }

            var amounts = GiftAuditContract.Read(entry);
            var kind = GiftAuditContract.Classify(entry, amounts);
            var target = kind switch
            {
                GiftAuditKind.Delivered => delivered,
                GiftAuditKind.Obligation => obligations,
                _ => null,
            };
            if (target is null)
            {
                continue;
            }

            var admin = string.IsNullOrWhiteSpace(entry.PrincipalName) ? entry.PrincipalId : entry.PrincipalName;
            if (!target.TryGetValue(admin, out var totals))
            {
                totals = target[admin] = new Totals();
            }

            totals.Add(amounts);
        }

        var deliveredLines = Lines(delivered);
        var obligationLines = Lines(obligations);
        var status = deliveredLines.Count == 0 && obligationLines.Count == 0 ? WeeklyGiftSummaryStatus.NoGifts : WeeklyGiftSummaryStatus.Ok;
        return new WeeklyAdminGiftReport(status, from, nowUtc, deliveredLines, obligationLines);
    }

    /// <summary>Builds the summary, or a report marked unavailable when the audit can't be read (never a silent zero).</summary>
    /// <param name="audit">The audit repository.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="onError">Called with the error.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async ValueTask<WeeklyAdminGiftReport> TryBuildAsync(IAdminAuditRepository audit, DateTime nowUtc, Action<Exception>? onError = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await BuildAsync(audit, nowUtc, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onError?.Invoke(ex);
            return WeeklyAdminGiftReport.Unavailable(nowUtc - Period, nowUtc);
        }
    }

    private static string CodeKey(AdminAuditEntry entry)
    {
        var args = entry.ArgumentsJson ?? string.Empty;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(args);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("id", out var id))
            {
                return id.ToString();
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // An unreadable row stands alone.
        }

        return entry.Id.ToString("N");
    }

    private static List<WeeklyAdminGiftLine> Lines(Dictionary<string, Totals> byAdmin) => byAdmin
        .Where(kv => kv.Value.Actions > 0)
        .OrderByDescending(kv => kv.Value.Items)
        .ThenByDescending(kv => kv.Value.Coins.Values.Sum(v => (decimal)v))
        .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
        .Select(kv => new WeeklyAdminGiftLine(kv.Key, kv.Value.Items, kv.Value.Coins, kv.Value.Zen, kv.Value.Actions, kv.Value.Unknown))
        .ToList();

    private sealed class Totals
    {
        public long Items { get; private set; }

        public SortedDictionary<string, long> Coins { get; } = new(StringComparer.OrdinalIgnoreCase);

        public long Zen { get; private set; }

        public int Actions { get; private set; }

        public int Unknown { get; private set; }

        public void Add(GiftAuditAmounts amounts)
        {
            this.Actions++;
            if (amounts.Invalid || amounts.Items is null || amounts.Coins is null)
            {
                this.Unknown++;
            }

            try
            {
                this.Items = checked(this.Items + (amounts.Items ?? 0));
                if (amounts.Coins is > 0 and var coins)
                {
                    var type = string.IsNullOrWhiteSpace(amounts.CoinType) ? "?" : amounts.CoinType;
                    this.Coins[type] = checked(this.Coins.GetValueOrDefault(type) + coins);
                }

                this.Zen = checked(this.Zen + (amounts.Zen ?? 0));
            }
            catch (OverflowException)
            {
                // A total past 64 bits isn't a number worth showing: the row counts as unknown.
                this.Unknown++;
            }
        }
    }
}
