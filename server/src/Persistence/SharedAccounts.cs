// <copyright file="SharedAccounts.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Persistence;

using System.Linq;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>An account as the shared (Season 6.3) database has it: the login and the coins.</summary>
/// <param name="LoginName">The login name.</param>
/// <param name="PasswordHash">The password hash.</param>
/// <param name="SecurityCode">The security code.</param>
/// <param name="EMail">The e-mail address.</param>
/// <param name="State">The account state (bans).</param>
/// <param name="LanguageIsoCode">The language.</param>
/// <param name="ChatBanUntil">The end of a chat ban.</param>
/// <param name="Coins">The coin balances.</param>
public sealed record SharedAccount(
    string LoginName,
    string PasswordHash,
    string SecurityCode,
    string EMail,
    AccountState State,
    string? LanguageIsoCode,
    DateTime? ChatBanUntil,
    CoinBalances Coins);

/// <summary>The coin balances of an account.</summary>
/// <param name="WCoinC">The WCoin (C).</param>
/// <param name="WCoinP">The WCoin (P).</param>
/// <param name="GoblinPoints">The Goblin points.</param>
public readonly record struct CoinBalances(int WCoinC, int WCoinP, int GoblinPoints)
{
    /// <summary>Gets a value indicating whether all balances are zero.</summary>
    public bool IsZero => this.WCoinC == 0 && this.WCoinP == 0 && this.GoblinPoints == 0;

    /// <summary>The balances of an account entity.</summary>
    /// <param name="account">The account.</param>
    /// <returns>Its balances.</returns>
    public static CoinBalances Of(Account account) => new(account.WCoinC, account.WCoinP, account.GoblinPoints);

    /// <summary>The difference between two balances.</summary>
    /// <param name="left">The later balances.</param>
    /// <param name="right">The earlier balances.</param>
    /// <returns>What changed.</returns>
    public static CoinBalances operator -(CoinBalances left, CoinBalances right) =>
        new(left.WCoinC - right.WCoinC, left.WCoinP - right.WCoinP, left.GoblinPoints - right.GoblinPoints);

    /// <summary>Writes the balances into an account entity.</summary>
    /// <param name="account">The account.</param>
    public void ApplyTo(Account account)
    {
        account.WCoinC = this.WCoinC;
        account.WCoinP = this.WCoinP;
        account.GoblinPoints = this.GoblinPoints;
    }
}

/// <summary>
/// The accounts and coins every season shares, kept in the shared (Season 6.3) database. A Season 9 server program
/// reads logins from it and adds its coin changes to it, so one sign-up plays both seasons and coins work in either.
/// </summary>
public interface ISharedAccountStore
{
    /// <summary>Finds an account by its login name.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account, or <c>null</c>.</returns>
    ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a change to an account's coins in one step and returns the new balances. A balance never goes below zero.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new balances, or <c>null</c> when the account doesn't exist.</returns>
    ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a change like <see cref="AddCoinsAsync"/> and returns the balances before and after it, so a caller can take
    /// back exactly what was applied: a balance kept at zero takes less than the change asked for. A store which can do
    /// both in one step overrides this; the default reads the balances first.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The balances before and after, or <c>null</c> when the account doesn't exist.</returns>
    async ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
    {
        if (await this.FindAsync(loginName, cancellationToken).ConfigureAwait(false) is not { } before
            || await this.AddCoinsAsync(loginName, change, cancellationToken).ConfigureAwait(false) is not { } after)
        {
            return null;
        }

        return (before.Coins, after);
    }

    /// <summary>
    /// Atomically applies all pending <see cref="CashShopCoinGrant"/> rows in the shared database for
    /// <paramref name="loginName"/> and returns the updated shared balances and applied delta.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="nowUtc">The UTC timestamp recorded in <c>AppliedAt</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The grant application result, or <c>null</c> if unsupported or missing.</returns>
    ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<SharedCoinGrantApplyResult?>(null);

    /// <summary>Updates the canonical <see cref="Account.State"/> in the shared database.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="state">The new account state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if a shared account row was updated; otherwise <c>false</c>.</returns>
    ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(false);

    /// <summary>Updates the canonical <see cref="Account.LanguageIsoCode"/> in the shared database.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="languageIsoCode">The normalized ISO language code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if a shared account row was updated; otherwise <c>false</c>.</returns>
    ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(false);

    /// <summary>
    /// Atomically records and settles a daily coin grant keyed by <c>vip-daily:{realm}:{canonicalAccountId:N}:{hostDay}</c>
    /// inside the canonical shared database, ensuring per-realm idempotent settlement when shadow account identifiers differ.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="hostDay">The host-zone day key (<c>yyyy-MM-dd</c>).</param>
    /// <param name="coinType">The coin currency.</param>
    /// <param name="amount">The positive grant amount.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="grantedBy">Optional grant source label.</param>
    /// <param name="reason">Serialized receipt metadata.</param>
    /// <param name="realm">Optional explicit realm identifier; defaults to <see cref="SharedCoinRealm.Current"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outbox write/settlement outcome, or <c>null</c> if unsupported or missing.</returns>
    ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(
        string loginName,
        string hostDay,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        string? realm = null,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult<SharedDailyOutboxResult?>(null);
}

/// <summary>Outcome of applying pending cash-shop coin grants in the shared database.</summary>
/// <param name="Balances">Canonical shared coin balances after applying grants.</param>
/// <param name="AppliedDelta">Net coin delta applied across all settled grants.</param>
/// <param name="AppliedCount">Number of pending grants marked as applied.</param>
public readonly record struct SharedCoinGrantApplyResult(CoinBalances Balances, CoinBalances AppliedDelta, int AppliedCount);

/// <summary>Outcome of recording and settling a keyed VIP daily outbox grant in the canonical shared database.</summary>
/// <param name="Balances">Canonical shared coin balances after processing the outbox.</param>
/// <param name="AppliedCount">Total pending shared grants settled in this call.</param>
/// <param name="WasInserted">Whether a new canonical grant row was inserted for the requested outbox reference.</param>
/// <param name="IsReferenceApplied">Whether the requested canonical daily grant row is applied.</param>
/// <param name="WasBalanceFull">Whether settlement could not apply because the canonical balance reached <c>int.MaxValue</c>.</param>
public readonly record struct SharedDailyOutboxResult(
    CoinBalances Balances,
    int AppliedCount,
    bool WasInserted,
    bool IsReferenceApplied,
    bool WasBalanceFull);

/// <summary>Safe summary of an active shared-account database outage (never holds credentials or connection strings).</summary>
/// <param name="OccurredAtUtc">UTC timestamp when verification first failed or last failed.</param>
/// <param name="Detail">Concise diagnostic message safe to display on the host overview.</param>
public sealed record SharedAccountOutage(DateTime OccurredAtUtc, string Detail);

/// <summary>
/// Safe summary of pre-existing accounts whose login names differ only by character case,
/// delaying enforcement of the database-level case-insensitive unique index until renamed manually.
/// </summary>
/// <param name="ClashingLogins">Exact account login names involved in case-insensitive clashes.</param>
/// <param name="GroupCount">Number of distinct lowercase login groups having more than one account.</param>
public sealed record LoginCaseConflictReport(IReadOnlyList<string> ClashingLogins, int GroupCount);

/// <summary>Tracks shared-account database availability for fail-closed logins and AdminPanel alerting.</summary>
public static class SharedAccountHealth
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, LoginCaseConflictReport> CaseConflictsByDatabase = new(StringComparer.Ordinal);
    private static SharedAccountOutage? _currentOutage;

    /// <summary>Gets the active shared-account DB outage, if any.</summary>
    public static SharedAccountOutage? CurrentOutage
    {
        get
        {
            lock (Sync)
            {
                return _currentOutage;
            }
        }
    }

    /// <summary>Gets the active case-duplicate account conflict report across initialized databases, if any.</summary>
    public static LoginCaseConflictReport? CurrentCaseConflicts
    {
        get
        {
            lock (Sync)
            {
                if (CaseConflictsByDatabase.Count == 0)
                {
                    return null;
                }

                var logins = CaseConflictsByDatabase.Values
                    .SelectMany(r => r.ClashingLogins)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static n => n, StringComparer.Ordinal)
                    .ToArray();
                if (logins.Length == 0)
                {
                    return null;
                }

                var groups = CaseConflictsByDatabase.Values.Sum(static r => r.GroupCount);
                return new LoginCaseConflictReport(logins, groups);
            }
        }
    }

    /// <summary>Records a shared-account DB communication/verification failure.</summary>
    /// <param name="exception">Optional exception describing the failure.</param>
    public static void RecordOutage(Exception? exception = null)
    {
        var summary = exception is null
            ? "Shared account database verification failed."
            : exception.GetType().Name;
        lock (Sync)
        {
            _currentOutage = new SharedAccountOutage(DateTime.UtcNow, summary);
        }
    }

    /// <summary>Clears any active shared-account DB outage after a successful shared DB verification or write.</summary>
    public static void RecordSuccess()
    {
        lock (Sync)
        {
            _currentOutage = null;
        }
    }

    /// <summary>Returns whether any initialized database currently has unresolved case-duplicate conflicts matching <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The candidate login name.</param>
    /// <returns><c>true</c> if the login name belongs to a known case-conflict group; otherwise <c>false</c>.</returns>
    public static bool IsCaseConflictLogin(string? loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        var candidate = loginName.Trim();
        lock (Sync)
        {
            foreach (var report in CaseConflictsByDatabase.Values)
            {
                foreach (var clashing in report.ClashingLogins)
                {
                    if (string.Equals(clashing, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    /// <summary>Records pre-existing case-duplicate accounts for a database so Admin Panel can alert the host.</summary>
    /// <param name="databaseKey">Normalized database identifier (<c>host:port/database</c>).</param>
    /// <param name="clashingLogins">The clashing login names to surface in Admin Panel.</param>
    /// <param name="groupCount">Number of distinct lowercase login groups with clashes.</param>
    public static void RecordLoginCaseConflicts(string databaseKey, IReadOnlyList<string> clashingLogins, int groupCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseKey);
        ArgumentNullException.ThrowIfNull(clashingLogins);

        if (clashingLogins.Count == 0 || groupCount <= 0)
        {
            ClearLoginCaseConflicts(databaseKey);
            return;
        }

        var copy = clashingLogins.ToArray();
        lock (Sync)
        {
            CaseConflictsByDatabase[databaseKey] = new LoginCaseConflictReport(copy, groupCount);
        }
    }

    /// <summary>Clears recorded case-duplicate account conflicts for the specified database.</summary>
    /// <param name="databaseKey">Normalized database identifier (<c>host:port/database</c>).</param>
    public static void ClearLoginCaseConflicts(string databaseKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseKey);
        lock (Sync)
        {
            CaseConflictsByDatabase.Remove(databaseKey);
        }
    }

    /// <summary>Clears all recorded case-duplicate account conflicts (for tests).</summary>
    public static void ClearAllLoginCaseConflicts()
    {
        lock (Sync)
        {
            CaseConflictsByDatabase.Clear();
        }
    }
}

/// <summary>The shared account store of this program; <c>null</c> in a Season 6.3 program, which owns the accounts.</summary>
public static class SharedAccountStore
{
    private static ISharedAccountStore? _current;

    /// <summary>Gets or sets the store (set at start-up by a Season 9 program). A test world has none.</summary>
    public static ISharedAccountStore? Current
    {
        get => HNMO.Interfaces.TestWorldScope.Current is null ? _current : null;
        set => _current = value;
    }
}
