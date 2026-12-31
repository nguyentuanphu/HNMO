// <copyright file="InMemorySharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Thread-safe in-memory implementation of <see cref="ICoordinatedSharedCoinStore"/> for offline testing and single-realm development.</summary>
public sealed class InMemorySharedAccountStore : ICoordinatedSharedCoinStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SharedAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<GrantRecord> _grants = [];
    private readonly HashSet<string> _references = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PreparedRecord> _prepared = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActiveCrossSeasonSession> _onlineSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _recoveryLocks = new(StringComparer.Ordinal);
    private readonly HashSet<long> _operationLocks = [];

    /// <summary>Gets or sets a value indicating whether logins must authenticate against and mirror from this store.</summary>
    public bool IsAuthoritativeForLogin { get; init; } = true;

    /// <summary>Gets or sets the lease duration after which an unrenewed cross-season session mark expires.</summary>
    public TimeSpan CrossSeasonLeaseDuration { get; set; } = ActiveCrossSeasonSession.DefaultLeaseDuration;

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
    public ValueTask<bool> EnsureAccountAsync(SharedAccount account, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(account);
        if (string.IsNullOrWhiteSpace(account.LoginName))
        {
            return new(false);
        }

        lock (this._gate)
        {
            var key = account.LoginName.Trim();
            this._accounts.TryAdd(key, account);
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
        => this.EnqueueAndApplyByReferenceAsync(
            loginName,
            hostDay,
            key => SharedCoinBalanceMath.BuildDailyGrantReference(realm, hostDay, key, coinType),
            coinType,
            amount,
            nowUtc,
            grantedBy,
            reason,
            cancellationToken);

    /// <inheritdoc />
    public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyAccountGrantAsync(
        string loginName,
        string hostKey,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        CancellationToken cancellationToken = default)
        => this.EnqueueAndApplyByReferenceAsync(
            loginName,
            hostKey,
            key => SharedCoinBalanceMath.BuildAccountGrantReference(hostKey, key, coinType),
            coinType,
            amount,
            nowUtc,
            grantedBy,
            reason,
            cancellationToken);

    /// <inheritdoc />
    public ValueTask<CrossSeasonSessionResult> TryAcquireCrossSeasonSessionAsync(
        string loginName,
        string season,
        int serverId,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(season))
        {
            return new(new CrossSeasonSessionResult(false, null));
        }

        var trimmedLogin = loginName.Trim();
        var trimmedSeason = season.Trim();
        var utcNow = nowUtc.ToUniversalTime();
        var staleBefore = utcNow - this.CrossSeasonLeaseDuration;
        lock (this._gate)
        {
            if (this._onlineSessions.TryGetValue(trimmedLogin, out var existing)
                && existing.UpdatedUtc > staleBefore
                && (!string.Equals(existing.Season, trimmedSeason, StringComparison.OrdinalIgnoreCase) || existing.ServerId != serverId))
            {
                return new(new CrossSeasonSessionResult(false, existing));
            }

            this._onlineSessions[trimmedLogin] = new ActiveCrossSeasonSession(trimmedLogin.ToLowerInvariant(), trimmedSeason, serverId, utcNow);
            return new(new CrossSeasonSessionResult(true, null));
        }
    }

    /// <inheritdoc />
    public ValueTask RenewCrossSeasonSessionAsync(
        string loginName,
        string season,
        int serverId,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(season))
        {
            return default;
        }

        var trimmedLogin = loginName.Trim();
        var trimmedSeason = season.Trim();
        lock (this._gate)
        {
            if (this._onlineSessions.TryGetValue(trimmedLogin, out var existing)
                && string.Equals(existing.Season, trimmedSeason, StringComparison.OrdinalIgnoreCase)
                && existing.ServerId == serverId)
            {
                this._onlineSessions[trimmedLogin] = existing with { UpdatedUtc = nowUtc.ToUniversalTime() };
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask<int> CleanupExpiredCrossSeasonSessionsAsync(DateTime staleBeforeUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cutoff = staleBeforeUtc.ToUniversalTime();
        var removed = 0;
        lock (this._gate)
        {
            var expiredKeys = this._onlineSessions
                .Where(kv => kv.Value.UpdatedUtc <= cutoff)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in expiredKeys)
            {
                this._onlineSessions.Remove(key);
                removed++;
            }
        }

        return new(removed);
    }

    /// <inheritdoc />
    public ValueTask<bool> HasPendingPreparedTransactionAsync(string loginName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new(false);
        }

        var trimmedLogin = loginName.Trim();
        lock (this._gate)
        {
            return new(this._prepared.Values.Any(r => string.Equals(r.LoginKey, trimmedLogin, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <inheritdoc />
    public ValueTask<DateTime?> GetOldestPendingPreparedTransactionUtcAsync(string loginName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return new((DateTime?)null);
        }

        var trimmedLogin = loginName.Trim();
        lock (this._gate)
        {
            DateTime? oldest = null;
            foreach (var record in this._prepared.Values)
            {
                if (string.Equals(record.LoginKey, trimmedLogin, StringComparison.OrdinalIgnoreCase)
                    && (oldest is null || record.CreatedUtc < oldest.Value))
                {
                    oldest = record.CreatedUtc;
                }
            }

            return new(oldest);
        }
    }

    /// <inheritdoc />
    public ValueTask ReleaseCrossSeasonSessionAsync(
        string loginName,
        string season,
        int serverId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(season))
        {
            return default;
        }

        var trimmedLogin = loginName.Trim();
        var trimmedSeason = season.Trim();
        lock (this._gate)
        {
            if (this._onlineSessions.TryGetValue(trimmedLogin, out var existing)
                && string.Equals(existing.Season, trimmedSeason, StringComparison.OrdinalIgnoreCase)
                && existing.ServerId == serverId)
            {
                this._onlineSessions.Remove(trimmedLogin);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(
        string loginName,
        CoinBalances change,
        string gid,
        long operationLockKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(gid))
        {
            return new((PreparedCoinTransaction?)null);
        }

        lock (this._gate)
        {
            if (this._prepared.ContainsKey(gid))
            {
                return new((PreparedCoinTransaction?)null);
            }

            var key = loginName.Trim();
            if (!this._accounts.TryGetValue(key, out var account))
            {
                return new((PreparedCoinTransaction?)null);
            }

            var before = account.Coins;
            var wc = (long)before.WCoinC + change.WCoinC;
            var wp = (long)before.WCoinP + change.WCoinP;
            var gp = (long)before.GoblinPoints + change.GoblinPoints;
            if (wc is < 0 or > int.MaxValue || wp is < 0 or > int.MaxValue || gp is < 0 or > int.MaxValue)
            {
                return new((PreparedCoinTransaction?)null);
            }

            if (!this._operationLocks.Add(operationLockKey))
            {
                return new((PreparedCoinTransaction?)null);
            }

            var after = new CoinBalances((int)wc, (int)wp, (int)gp);
            this._accounts[key] = account with { Coins = after };
            this._prepared[gid] = new PreparedRecord(key, change, DateTime.UtcNow);

            return new((PreparedCoinTransaction?)new PreparedCoinTransaction(
                gid,
                before,
                after,
                new ReleaseAction(() =>
                {
                    lock (this._gate)
                    {
                        this._operationLocks.Remove(operationLockKey);
                    }
                })));
        }
    }

    /// <inheritdoc />
    public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(gid))
        {
            lock (this._gate)
            {
                this._prepared.Remove(gid);
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(gid))
        {
            lock (this._gate)
            {
                if (this._prepared.Remove(gid, out var record) && this._accounts.TryGetValue(record.LoginKey, out var account))
                {
                    var undo = new CoinBalances(-record.Delta.WCoinC, -record.Delta.WCoinP, -record.Delta.GoblinPoints);
                    this._accounts[record.LoginKey] = account with { Coins = SharedCoinBalanceMath.ApplyClamped(account.Coins, undo) };
                }
            }
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prefix = $"hnmo:{SharedCoinRealm.Resolve(realmId)}:";
        lock (this._gate)
        {
            IReadOnlyList<string> matches = this._prepared.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            return new(matches);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ListOtherRealmPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prefix = $"hnmo:{SharedCoinRealm.Resolve(realmId)}:";
        lock (this._gate)
        {
            IReadOnlyList<string> others = this._prepared.Keys
                .Where(k => k.StartsWith("hnmo:", StringComparison.Ordinal) && !k.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
            return new(others);
        }
    }

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = SharedCoinRealm.Resolve(realmId);
        lock (this._gate)
        {
            if (!this._recoveryLocks.Add(resolved))
            {
                return new((IAsyncDisposable?)null);
            }

            return new((IAsyncDisposable?)new ReleaseAction(() =>
            {
                lock (this._gate)
                {
                    this._recoveryLocks.Remove(resolved);
                }
            }));
        }
    }

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (this._gate)
        {
            if (!this._operationLocks.Add(operationLockKey))
            {
                return new((IAsyncDisposable?)null);
            }

            return new((IAsyncDisposable?)new ReleaseAction(() =>
            {
                lock (this._gate)
                {
                    this._operationLocks.Remove(operationLockKey);
                }
            }));
        }
    }

    private ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyByReferenceAsync(
        string loginName,
        string hostKey,
        Func<string, string> buildReference,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(hostKey) || amount < 0)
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

            var reference = buildReference(key);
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

    private sealed record PreparedRecord(string LoginKey, CoinBalances Delta, DateTime CreatedUtc);

    private sealed class ReleaseAction(Action release) : IAsyncDisposable
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref this._released, 1) == 0)
            {
                release();
            }

            return default;
        }
    }
}
