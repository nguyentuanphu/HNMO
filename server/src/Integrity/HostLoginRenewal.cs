// <copyright file="HostLoginRenewal.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using HNMO.Security.Core;

/// <summary>The steps of the host sign-in renewal on the Community plan.</summary>
public enum HostLoginState
{
    /// <summary>Nothing to do: everything works.</summary>
    Active,

    /// <summary>An early reminder in the admin panel; everything works.</summary>
    EarlyReminder,

    /// <summary>A reminder in the admin panel and for the game masters; everything works.</summary>
    Reminder,

    /// <summary>No new accounts or characters and one game realm; existing players keep playing.</summary>
    Restricted,

    /// <summary>The next start waits for the host's sign-in; a running server keeps running.</summary>
    StartLocked,
}

/// <summary>A time in which the Hub could not be reached (in the Hub's time); its days are not counted.</summary>
/// <param name="FromUtc">The beginning.</param>
/// <param name="ToUtc">The end.</param>
public sealed record HubOutage(DateTimeOffset FromUtc, DateTimeOffset ToUtc);

/// <summary>What the renewal is decided from.</summary>
/// <param name="Claim">The Hub's signed setting; none: no rule.</param>
/// <param name="SignedNowUtc">The newest time the Hub has signed for this host; never this computer's clock.</param>
/// <param name="SignedInAtUtc">The last sign-in named by the signed account link, if any.</param>
/// <param name="Outages">The times in which the Hub could not be reached.</param>
/// <param name="LocalPaidPlan">Whether a valid paid licence is installed here.</param>
/// <param name="HubUnreachablePastGrace">Whether the Hub has been unreachable, without a break, for longer than its grace.</param>
public sealed record HostLoginInputs(
    HostLoginClaim? Claim,
    DateTimeOffset? SignedNowUtc,
    DateTimeOffset? SignedInAtUtc = null,
    IReadOnlyList<HubOutage>? Outages = null,
    bool LocalPaidPlan = false,
    bool HubUnreachablePastGrace = false);

/// <summary>The renewal's state for this host.</summary>
/// <param name="State">The state.</param>
/// <param name="Applies">Whether the renewal applies to this host at all.</param>
/// <param name="DaysUsed">The whole days counted since the last sign-in.</param>
/// <param name="Days">The thresholds in force.</param>
/// <param name="CountedFromUtc">The moment the count starts, if it applies.</param>
public sealed record HostLoginStatus(
    HostLoginState State,
    bool Applies,
    int DaysUsed,
    HostLoginDays Days,
    DateTimeOffset? CountedFromUtc = null)
{
    /// <summary>Gets the status of a host without the rule.</summary>
    public static HostLoginStatus NotApplicable { get; } = new(HostLoginState.Active, false, 0, HostLoginDays.Default);

    /// <summary>Gets a value indicating whether new accounts, new characters and further realms wait for the host's sign-in.</summary>
    public bool IsRestricted => this.State >= HostLoginState.Restricted;

    /// <summary>Gets a value indicating whether the next start waits for the host's sign-in.</summary>
    public bool IsStartLocked => this.State == HostLoginState.StartLocked;

    /// <summary>Gets the whole days left before new accounts and characters are paused.</summary>
    public int DaysUntilRestricted => Math.Max(0, this.Days.Restrict - this.DaysUsed);

    /// <summary>Gets the whole days left before the next start waits for the host's sign-in.</summary>
    public int DaysUntilLocked => Math.Max(0, this.Days.Lock - this.DaysUsed);
}

/// <summary>
/// The host sign-in renewal of the Community plan: each sign-in of the host to the HNMO account gives a new period; the
/// thresholds, the switch and the exemption are the Hub's and signed. This class only decides; it reads and stops nothing.
/// Everything unknown (no setting, no signed time) means <see cref="HostLoginState.Active"/>.
/// </summary>
public static class HostLoginRenewal
{
    /// <summary>The most outages kept.</summary>
    public const int MaximumOutages = 128;

    /// <summary>An outage shorter than this is a hiccup, not a lost day.</summary>
    public static readonly TimeSpan MinimumOutage = TimeSpan.FromHours(1);

    /// <summary>Decides the state.</summary>
    /// <param name="inputs">The inputs.</param>
    /// <returns>The state.</returns>
    public static HostLoginStatus Evaluate(HostLoginInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Claim is not { Enabled: true, Exempt: false, Paid: false } claim
            || !claim.Days.IsSafe
            || inputs.LocalPaidPlan
            || inputs.SignedNowUtc is not { } now)
        {
            return HostLoginStatus.NotApplicable;
        }

        var from = claim.CountFrom;
        if (claim.SignedInAt is { } known && known > from)
        {
            from = known;
        }

        if (inputs.SignedInAtUtc is { } signedIn && signedIn > from)
        {
            from = signedIn;
        }

        var counted = now - from - LostTime(inputs.Outages, from, now);
        var days = counted <= TimeSpan.Zero ? 0 : (int)Math.Min(HostLoginDays.Maximum, Math.Floor(counted.TotalDays));
        var state = days >= claim.Days.Lock ? HostLoginState.StartLocked
            : days >= claim.Days.Restrict ? HostLoginState.Restricted
            : days >= claim.Days.Remind ? HostLoginState.Reminder
            : days >= claim.Days.Early ? HostLoginState.EarlyReminder
            : HostLoginState.Active;

        if (inputs.HubUnreachablePastGrace && state >= HostLoginState.Restricted)
        {
            // The host could not sign in now even when they wanted to: only the reminder stays.
            state = HostLoginState.Reminder;
        }

        return new HostLoginStatus(state, true, days, claim.Days, from);
    }

    /// <summary>
    /// Adds the outage which has just ended to the list. It is placed by the Hub's time and never reaches back before the
    /// last time the Hub signed something for this host.
    /// </summary>
    /// <param name="outages">The outages so far.</param>
    /// <param name="unreachableSince">When the Hub became unreachable (this computer's clock); none: it was reachable.</param>
    /// <param name="localNow">Now (this computer's clock).</param>
    /// <param name="hubNow">Now (the Hub's time), if the Hub named it.</param>
    /// <param name="lastSignedUtc">The newest signed time before this contact, if any.</param>
    /// <returns>The outages, the new one included when it counts.</returns>
    public static IReadOnlyList<HubOutage> CloseOutage(
        IReadOnlyList<HubOutage>? outages,
        DateTimeOffset? unreachableSince,
        DateTimeOffset localNow,
        DateTimeOffset? hubNow,
        DateTimeOffset? lastSignedUtc)
    {
        var known = outages ?? [];
        if (unreachableSince is not { } since || localNow - since < MinimumOutage)
        {
            return known;
        }

        var to = hubNow ?? localNow;
        var from = to - (localNow - since);
        if (lastSignedUtc is { } signed && signed > from)
        {
            from = signed;
        }

        foreach (var outage in known)
        {
            if (outage.ToUtc > from)
            {
                from = outage.ToUtc;
            }
        }

        return to - from < MinimumOutage
            ? known
            : [.. known.Skip(Math.Max(0, known.Count + 1 - MaximumOutages)), new HubOutage(from, to)];
    }

    private static TimeSpan LostTime(IReadOnlyList<HubOutage>? outages, DateTimeOffset from, DateTimeOffset to)
    {
        var lost = TimeSpan.Zero;
        var reached = from;
        foreach (var outage in (outages ?? []).OrderBy(o => o.FromUtc))
        {
            var start = outage.FromUtc > reached ? outage.FromUtc : reached;
            var end = outage.ToUtc < to ? outage.ToUtc : to;
            if (end > start)
            {
                lost += end - start;
                reached = end;
            }
        }

        return lost;
    }
}
