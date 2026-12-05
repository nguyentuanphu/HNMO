// <copyright file="PaymentsSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.GameLogic.PlugIns;

/// <summary>The totals of the payments overview.</summary>
/// <param name="CreditedVnd30Days">VND credited in the last 30 days.</param>
/// <param name="CreditedCoins30Days">Coins credited in the last 30 days.</param>
/// <param name="CreditedCount30Days">Top-ups credited in the last 30 days.</param>
/// <param name="CreditedVndAll">VND credited in the kept list.</param>
/// <param name="PendingCount">Top-ups still waiting for the money (not expired).</param>
/// <param name="RejectedCount">Rejected top-ups.</param>
/// <param name="Days">The credited top-ups per day and method, newest day first.</param>
internal sealed record PaymentsSummary(
    long CreditedVnd30Days,
    long CreditedCoins30Days,
    int CreditedCount30Days,
    long CreditedVndAll,
    int PendingCount,
    int RejectedCount,
    IReadOnlyList<PaymentsDay> Days)
{
    /// <summary>The method of the bank top-ups.</summary>
    public const string BankMethod = "bank";

    /// <summary>Gets the summary of no top-ups.</summary>
    public static PaymentsSummary Empty { get; } = new(0, 0, 0, 0, 0, 0, []);

    /// <summary>Sums up the top-ups.</summary>
    /// <param name="topUps">The top-ups.</param>
    /// <param name="zone">The timezone of the days.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The summary.</returns>
    public static PaymentsSummary From(IEnumerable<BankTopUpPending> topUps, TimeZoneInfo zone, DateTime nowUtc)
    {
        var list = topUps.ToList();
        var credited = list.Where(t => t.Status == BankTopUpPendingStatus.Credited).ToList();
        var since = nowUtc.AddDays(-30);
        var recent = credited.Where(t => (t.DoneUtc ?? t.CreatedUtc) >= since).ToList();
        var days = credited
            .GroupBy(t => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t.DoneUtc ?? t.CreatedUtc, DateTimeKind.Utc), zone)))
            .OrderByDescending(g => g.Key)
            .Select(g => new PaymentsDay(g.Key, BankMethod, g.Count(), g.Sum(t => t.AmountVnd), g.Sum(t => (long)t.Coins)))
            .ToList();
        return new PaymentsSummary(
            recent.Sum(t => t.AmountVnd),
            recent.Sum(t => (long)t.Coins),
            recent.Count,
            credited.Sum(t => t.AmountVnd),
            list.Count(t => t.IsOpen(nowUtc)),
            list.Count(t => t.Status == BankTopUpPendingStatus.Rejected),
            days);
    }
}
