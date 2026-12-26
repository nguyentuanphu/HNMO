// <copyright file="WeeklyAdminGiftSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>One admin's line of the legacy weekly gift summary row (K4).</summary>
/// <param name="AdminName">The admin's login name.</param>
/// <param name="ItemsGiven">Items given (a gift code counts what players claimed).</param>
/// <param name="CoinsGiven">Coins given.</param>
/// <param name="Actions">How many audited gift actions.</param>
public sealed record WeeklyAdminGiftRow(string AdminName, long ItemsGiven, long CoinsGiven, int Actions);

/// <summary>Whether the weekly gift summary could be read and interpreted.</summary>
public enum WeeklyGiftSummaryStatus
{
    /// <summary>Read; all applicable rows were interpreted and aggregated.</summary>
    Ok,

    /// <summary>Read; no gift in the period.</summary>
    NoGifts,

    /// <summary>Read, but one or more applicable rows were incomplete, malformed, or overflowed.</summary>
    Incomplete,

    /// <summary>The audit couldn't be read: nothing shown is a trustworthy zero.</summary>
    Unavailable,
}

/// <summary>One admin's line of the weekly gift summary (K4). Every currency stays apart.</summary>
/// <param name="AdminName">The admin's login name (the issuer the row names).</param>
/// <param name="Items">Item pieces.</param>
/// <param name="CoinsByType">Coins per coin type (<see cref="GiftAuditContract.UnknownCurrency"/> when the row doesn't say which).</param>
/// <param name="Zen">Zen.</param>
/// <param name="Actions">How many audited gift actions (equals <paramref name="ObservedActions"/>).</param>
/// <param name="UnknownAmounts">Distinct rows whose amounts were missing, malformed, or overflowed (<paramref name="IncompleteActions"/> + <paramref name="RejectedActions"/>).</param>
/// <param name="ObservedActions">Total applicable gift rows observed.</param>
/// <param name="AcceptedActions">Rows accepted and committed atomically.</param>
/// <param name="IncompleteActions">Rows with missing historical fields or unknown currency.</param>
/// <param name="RejectedActions">Rows rejected due to malformed JSON, invalid values, or 64-bit overflow.</param>
public sealed record WeeklyAdminGiftLine(
    string AdminName,
    long Items,
    IReadOnlyDictionary<string, long> CoinsByType,
    long Zen,
    int Actions,
    int UnknownAmounts,
    int ObservedActions = 0,
    int AcceptedActions = 0,
    int IncompleteActions = 0,
    int RejectedActions = 0);

/// <summary>The weekly gift summary (K4).</summary>
/// <param name="Status">Whether it could be read and whether all rows were complete.</param>
/// <param name="FromUtc">The start of the rolling window (UTC).</param>
/// <param name="ToUtc">The end of the window (UTC).</param>
/// <param name="Delivered">Gifts that reached their recipients, per admin.</param>
/// <param name="Obligations">Gifts promised but not delivered yet (Gift Box letters sent, gift codes saved), per admin.</param>
/// <param name="ObservedActions">Total applicable rows observed across Delivered and Obligations.</param>
/// <param name="AcceptedActions">Total accepted rows.</param>
/// <param name="IncompleteActions">Total incomplete rows.</param>
/// <param name="RejectedActions">Total rejected rows.</param>
public sealed record WeeklyAdminGiftReport(
    WeeklyGiftSummaryStatus Status,
    DateTime FromUtc,
    DateTime ToUtc,
    IReadOnlyList<WeeklyAdminGiftLine> Delivered,
    IReadOnlyList<WeeklyAdminGiftLine> Obligations,
    int ObservedActions = 0,
    int AcceptedActions = 0,
    int IncompleteActions = 0,
    int RejectedActions = 0)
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
/// obligations (Gift Box letters, gift codes) are kept apart, and so is every currency. Each row is aggregated
/// atomically with checked 64-bit arithmetic and assigned exactly one outcome.
/// </summary>
public static class WeeklyAdminGiftSummary
{
    /// <summary>The period of the summary.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromDays(7);

    /// <summary>The operations read.</summary>
    public static readonly IReadOnlyCollection<string> SummaryOperations = [.. GiftAuditContract.Operations.Where(o => o != GiftAuditContract.Reservation)];

    /// <summary>Builds the flat per-admin weekly gift rows for the dashboard card, backed by <see cref="BuildReportAsync"/>.</summary>
    /// <param name="audit">The audit repository.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows, the most generous admin first.</returns>
    public static async ValueTask<IReadOnlyList<WeeklyAdminGiftRow>> BuildAsync(IAdminAuditRepository audit, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var report = await BuildReportAsync(audit, nowUtc, cancellationToken).ConfigureAwait(false);
        var byAdmin = new Dictionary<string, (long Items, long Coins, int Actions)>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in report.Delivered.Concat(report.Obligations))
        {
            var lineCoins = line.CoinsByType.Values.Aggregate(0L, static (acc, v) => checked(acc + v));
            if (line.Items == 0 && lineCoins == 0)
            {
                continue;
            }

            byAdmin.TryGetValue(line.AdminName, out var current);
            byAdmin[line.AdminName] = (
                checked(current.Items + line.Items),
                checked(current.Coins + lineCoins),
                checked(current.Actions + line.AcceptedActions + line.IncompleteActions));
        }

        return byAdmin
            .OrderByDescending(kv => (decimal)kv.Value.Items + kv.Value.Coins)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new WeeklyAdminGiftRow(kv.Key, kv.Value.Items, kv.Value.Coins, kv.Value.Actions))
            .ToList();
    }

    /// <summary>Builds the full report. Throws when the audit can't be read; see <see cref="TryBuildReportAsync"/>.</summary>
    /// <param name="audit">The audit repository.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async ValueTask<WeeklyAdminGiftReport> BuildReportAsync(IAdminAuditRepository audit, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        var from = nowUtc - Period;
        var entries = await audit.ReadForSummarySinceAsync(from, SummaryOperations, cancellationToken).ConfigureAwait(false);
        var delivered = new Dictionary<string, Totals>(StringComparer.OrdinalIgnoreCase);
        var obligations = new Dictionary<string, Totals>(StringComparer.OrdinalIgnoreCase);

        // A gift code saved again replaces what it promised: only its latest save in the window counts.
        var latestCodeSaves = entries
            .Where(e => e.Operation == GiftAuditContract.GiftCodeSave && e.StartedAt <= nowUtc)
            .GroupBy(CodeKey)
            .Select(g => g.OrderByDescending(e => e.StartedAt).ThenByDescending(e => e.CompletedAt).ThenByDescending(e => e.Id).First().Id)
            .ToHashSet();

        foreach (var entry in entries.Where(e => e.StartedAt >= from && e.StartedAt <= nowUtc))
        {
            if (entry.Operation == GiftAuditContract.GiftCodeSave && !latestCodeSaves.Contains(entry.Id))
            {
                continue;
            }

            var amounts = GiftAuditContract.Read(entry);
            var kind = GiftAuditContract.Classify(entry, amounts);
            if (string.Equals(entry.Outcome, "Pending", StringComparison.OrdinalIgnoreCase))
            {
                amounts = amounts with { Items = null, Coins = null, Zen = null, Incomplete = true };
            }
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
        var observed = checked(deliveredLines.Sum(l => l.ObservedActions) + obligationLines.Sum(l => l.ObservedActions));
        var accepted = checked(deliveredLines.Sum(l => l.AcceptedActions) + obligationLines.Sum(l => l.AcceptedActions));
        var incomplete = checked(deliveredLines.Sum(l => l.IncompleteActions) + obligationLines.Sum(l => l.IncompleteActions));
        var rejected = checked(deliveredLines.Sum(l => l.RejectedActions) + obligationLines.Sum(l => l.RejectedActions));

        var status = observed == 0
            ? WeeklyGiftSummaryStatus.NoGifts
            : (incomplete > 0 || rejected > 0)
                ? WeeklyGiftSummaryStatus.Incomplete
                : WeeklyGiftSummaryStatus.Ok;

        return new WeeklyAdminGiftReport(status, from, nowUtc, deliveredLines, obligationLines, observed, accepted, incomplete, rejected);
    }

    /// <summary>Builds the report, or a report marked unavailable when the audit can't be read (never a silent zero).</summary>
    /// <param name="audit">The audit repository.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="onError">Called with the error.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    public static async ValueTask<WeeklyAdminGiftReport> TryBuildReportAsync(IAdminAuditRepository audit, DateTime nowUtc, Action<Exception>? onError = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await BuildReportAsync(audit, nowUtc, cancellationToken).ConfigureAwait(false);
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
            using var doc = JsonDocument.Parse(args);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String)
            {
                var raw = id.GetString()?.Trim();
                if (!string.IsNullOrEmpty(raw) && raw.Length <= 128)
                {
                    return $"code:{raw}";
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable row stands alone.
        }

        return $"entry:{entry.Id:N}";
    }

    private static List<WeeklyAdminGiftLine> Lines(Dictionary<string, Totals> byAdmin) => byAdmin
        .Where(kv => kv.Value.ObservedActions > 0)
        .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
        .Select(kv => new WeeklyAdminGiftLine(
            kv.Key,
            kv.Value.Items,
            kv.Value.Coins,
            kv.Value.Zen,
            kv.Value.ObservedActions,
            kv.Value.UnknownAmounts,
            kv.Value.ObservedActions,
            kv.Value.AcceptedActions,
            kv.Value.IncompleteActions,
            kv.Value.RejectedActions))
        .ToList();

    private sealed class Totals
    {
        public long Items { get; private set; }

        public SortedDictionary<string, long> Coins { get; } = new(StringComparer.OrdinalIgnoreCase);

        public long Zen { get; private set; }

        public int ObservedActions { get; private set; }

        public int AcceptedActions { get; private set; }

        public int IncompleteActions { get; private set; }

        public int RejectedActions { get; private set; }

        public int UnknownAmounts => checked(this.IncompleteActions + this.RejectedActions);

        public void Add(GiftAuditAmounts amounts)
        {
            this.ObservedActions = checked(this.ObservedActions + 1);
            if (amounts.Invalid)
            {
                this.RejectedActions = checked(this.RejectedActions + 1);
                return;
            }

            long nextItems;
            long nextZen;
            string? coinBucket = null;
            long nextCoins = 0;

            try
            {
                nextItems = checked(this.Items + (amounts.Items ?? 0));
                if (amounts.Coins is > 0 and var coins)
                {
                    coinBucket = string.IsNullOrWhiteSpace(amounts.CoinType) ? GiftAuditContract.UnknownCurrency : amounts.CoinType;
                    nextCoins = checked(this.Coins.GetValueOrDefault(coinBucket) + coins);
                }

                nextZen = checked(this.Zen + (amounts.Zen ?? 0));
            }
            catch (OverflowException)
            {
                this.RejectedActions = checked(this.RejectedActions + 1);
                return;
            }

            this.Items = nextItems;
            if (coinBucket is not null)
            {
                this.Coins[coinBucket] = nextCoins;
            }

            this.Zen = nextZen;
            if (amounts.Incomplete)
            {
                this.IncompleteActions = checked(this.IncompleteActions + 1);
            }
            else
            {
                this.AcceptedActions = checked(this.AcceptedActions + 1);
            }
        }
    }
}
