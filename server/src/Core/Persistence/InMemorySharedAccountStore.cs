// <copyright file="InMemorySharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Thread-safe in-memory implementation of <see cref="ISharedAccountStore"/> for offline testing and single-realm development.</summary>
public sealed class InMemorySharedAccountStore : ISharedAccountStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SharedAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<GrantRecord> _grants = [];
    private readonly HashSet<string> _references = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Inserts or replaces a shared account entry.</summary>
    /// <param name="account">The shared account record.</param>
    public void UpsertAccount(SharedAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.LoginName);

        lock (this._gate)
        {
            this._accounts[account.LoginName.Trim()] = account;
        }
    }

    /// <summary>Queues a pending coin grant for later application by <see cref="ApplyPendingGrantsAsync"/>.</summary>
    /// <param name="loginName">Target account login name.</param>
    /// <param name="coinType">Coin currency type.</param>
    /// <param name="amount">Grant amount (must be non-negative).</param>
    /// <param name="createdAtUtc">Creation timestamp.</param>
    /// <param name="reference">Unique idempotency reference.</param>
    /// <param name="grantedBy">Optional issuer name.</param>
    /// <param name="reason">Optional reason text.</param>
    /// <returns><c>true</c> if inserted; <c>false</c> if <paramref name="reference"/> already existed.</returns>
    public bool EnqueuePendingGrant(
        string loginName,
        CashShopCoinType coinType,
        int amount,
        DateTime createdAtUtc,
        string reference,
        string? grantedBy = null,
        string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        lock (this._gate)
        {
            if (!this._references.Add(reference))
            {
                return false;
            }

            this._grants.Add(new GrantRecord(loginName.Trim(), coinType, amount, createdAtUtc, reference, grantedBy, reason));
            return true;
        }
    }

    /// <inheritdoc />
    public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new((SharedAccount?)null);
        }

        lock (this._gate)
        {
            return new(this._accounts.GetValueOrDefault(loginName.Trim()));
        }
    }

    /// <inheritdoc />
    public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        => (await this.AddCoinsAndReportAsync(loginName, change, cancellationToken).ConfigureAwait(false))?.After;

    /// <inheritdoc />
    public ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new(((CoinBalances, CoinBalances)?)null);
        }

        lock (this._gate)
        {
            var key = loginName.Trim();
            if (!this._accounts.TryGetValue(key, out var account))
            {
                return new(((CoinBalances, CoinBalances)?)null);
            }

            var before = account.Coins;
            var after = SharedCoinBalanceMath.ApplyClamped(before, change);
            this._accounts[key] = account with { Coins = after };
            return new((before, after));
        }
    }

    /// <inheritdoc />
    public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new((SharedCoinGrantApplyResult?)null);
        }

        lock (this._gate)
        {
            var key = loginName.Trim();
            if (!this._accounts.TryGetValue(key, out var account))
            {
                return new((SharedCoinGrantApplyResult?)null);
            }

            var result = this.ApplyPendingLocked(key, account, nowUtc, out _);
            return new((SharedCoinGrantApplyResult?)result);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new(false);
        }

        lock (this._gate)
        {
            var key = loginName.Trim();
            if (!this._accounts.TryGetValue(key, out var account))
            {
                return new(false);
            }

            this._accounts[key] = account with { State = state };
            return new(true);
        }
    }

    /// <inheritdoc />
    public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(
        string loginName,
        string hostDay,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        string? realm = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(hostDay) || amount < 0)
        {
            return new((SharedDailyOutboxResult?)null);
        }

        lock (this._gate)
        {
            var key = loginName.Trim();
            if (!this._accounts.TryGetValue(key, out var account))
            {
                return new((SharedDailyOutboxResult?)null);
            }

            var reference = SharedCoinBalanceMath.BuildDailyGrantReference(realm, hostDay, key, coinType);
            var wasInserted = this._references.Add(reference);
            if (wasInserted)
            {
                this._grants.Add(new GrantRecord(key, coinType, amount, nowUtc, reference, grantedBy, reason));
            }

            var applied = this.ApplyPendingLocked(key, account, nowUtc, out var fullRefs);
            var grant = this._grants.FirstOrDefault(g => string.Equals(g.Reference, reference, StringComparison.OrdinalIgnoreCase));
            var isRefApplied = grant?.AppliedAtUtc is not null;
            var wasFull = fullRefs.Contains(reference);
            return new((SharedDailyOutboxResult?)new SharedDailyOutboxResult(applied.Balances, applied.AppliedCount, wasInserted, isRefApplied, wasFull));
        }
    }

    private SharedCoinGrantApplyResult ApplyPendingLocked(string key, SharedAccount account, DateTime nowUtc, out HashSet<string> fullReferences)
    {
        fullReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = account.Coins;
        var appliedDelta = default(CoinBalances);
        var appliedCount = 0;

        foreach (var grant in this._grants
                     .Where(g => string.Equals(g.LoginName, key, StringComparison.OrdinalIgnoreCase) && g.AppliedAtUtc is null)
                     .OrderBy(g => g.CreatedAtUtc)
                     .ThenBy(g => g.Reference, StringComparer.Ordinal))
        {
            if (!SharedCoinBalanceMath.TryApplyGrant(current, grant.CoinType, grant.Amount, out var next, out var delta))
            {
                fullReferences.Add(grant.Reference);
                continue;
            }

            current = next;
            appliedDelta = new CoinBalances(
                appliedDelta.WCoinC + delta.WCoinC,
                appliedDelta.WCoinP + delta.WCoinP,
                appliedDelta.GoblinPoints + delta.GoblinPoints);
            grant.AppliedAtUtc = nowUtc;
            appliedCount++;
        }

        if (appliedCount > 0)
        {
            this._accounts[key] = account with { Coins = current };
        }

        return new SharedCoinGrantApplyResult(current, appliedDelta, appliedCount);
    }

    private sealed class GrantRecord(
        string loginName,
        CashShopCoinType coinType,
        int amount,
        DateTime createdAtUtc,
        string reference,
        string? grantedBy,
        string? reason)
    {
        public string LoginName { get; } = loginName;

        public CashShopCoinType CoinType { get; } = coinType;

        public int Amount { get; } = amount;

        public DateTime CreatedAtUtc { get; } = createdAtUtc;

        public string Reference { get; } = reference;

        public string? GrantedBy { get; } = grantedBy;

        public string? Reason { get; } = reason;

        public DateTime? AppliedAtUtc { get; set; }
    }
}
