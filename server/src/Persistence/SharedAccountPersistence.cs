// <copyright file="SharedAccountPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Provides persistence contexts and row-store access bound to the canonical shared database (<c>hnmo</c>)
/// rather than a secondary realm database, so shared account creation, credentials, bans, and coin grants
/// never fork into <c>hnmo_s9</c> or get undone by <c>MirrorAsync</c>.
/// </summary>
public interface ISharedPersistenceContextProvider
{
    /// <summary>Gets the optional shared feature-row backend (<c>hnmo.player_feature_state</c> in shared DB).</summary>
    IHnmoPlayerStateRowBackend? RowBackend => null;

    /// <summary>
    /// Gets a value indicating whether this provider targets a separate database from the process's primary database.
    /// Returns <see langword="false"/> when both point at the same database (e.g. standalone Shared Host on <c>hnmo</c>).
    /// </summary>
    bool IsSeparateDatabase => true;

    /// <summary>Creates a player context against the shared account database.</summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns>The player context.</returns>
    IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration);

    /// <summary>
    /// Creates a player context against the shared account database, optionally without a seeded world <see cref="GameConfiguration"/>.
    /// Defaults to forwarding to <see cref="CreateNewPlayerContext(GameConfiguration)"/>.
    /// </summary>
    /// <param name="gameConfiguration">The optional game configuration.</param>
    /// <returns>The player context.</returns>
    IPlayerContext CreateSharedPlayerContext(GameConfiguration? gameConfiguration)
        => this.CreateNewPlayerContext(gameConfiguration!);
}

/// <summary>Resolves the effective shared-account persistence provider for primary, secondary, and test hosts.</summary>
public static class SharedPersistenceResolver
{
    /// <summary>
    /// Resolves the shared persistence provider: an explicit DI <paramref name="explicitShared"/> takes priority,
    /// followed by <see cref="SharedAccountStore.Current"/> when it implements <see cref="ISharedPersistenceContextProvider"/>
    /// or <see cref="IPersistenceContextProvider"/>, and otherwise falling back to <paramref name="realmPersistence"/>.
    /// </summary>
    /// <param name="realmPersistence">The local realm persistence provider.</param>
    /// <param name="explicitShared">Optional explicit DI shared persistence provider.</param>
    /// <param name="fallbackRows">Optional fallback row backend.</param>
    /// <returns>The resolved shared persistence provider.</returns>
    public static ISharedPersistenceContextProvider Resolve(
        IPersistenceContextProvider realmPersistence,
        ISharedPersistenceContextProvider? explicitShared = null,
        IHnmoPlayerStateRowBackend? fallbackRows = null)
        => ResolveForSeason(realmPersistence, explicitShared, fallbackRows, HnmoSeasonInstance.IsSecondary);

    internal static ISharedPersistenceContextProvider ResolveForSeason(
        IPersistenceContextProvider realmPersistence,
        ISharedPersistenceContextProvider? explicitShared,
        IHnmoPlayerStateRowBackend? fallbackRows,
        bool isSecondary)
    {
        ArgumentNullException.ThrowIfNull(realmPersistence);
        if (explicitShared is not null)
        {
            return explicitShared;
        }

        if (SharedAccountStore.Current is ISharedPersistenceContextProvider storeShared)
        {
            return storeShared;
        }

        if (SharedAccountStore.Current is IPersistenceContextProvider sharedProvider)
        {
            return new PersistenceAdapter(sharedProvider, fallbackRows, isSeparateDatabase: !ReferenceEquals(sharedProvider, realmPersistence));
        }

        if ((isSecondary || HnmoSeasonInstance.UsesSeparateSharedDatabase()) && !realmPersistence.IsInMemory)
        {
            throw new InvalidOperationException("Shared account store is unavailable for a realm using a separate shared database; refusing fallback to realm database.");
        }

        return new PersistenceAdapter(realmPersistence, fallbackRows, isSeparateDatabase: false);
    }

    /// <summary>
    /// Applies pending cash-shop coin grants directly in a shared <see cref="IPlayerContext"/>.
    /// </summary>
    /// <param name="context">The shared player context.</param>
    /// <param name="loginName">The account login name.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resulting balances, applied delta, and applied grant count; or <c>null</c> if the account does not exist.</returns>
    public static async ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsInContextAsync(
        IPlayerContext context,
        string loginName,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return null;
        }

        var pending = await context.GetPendingCashShopCoinGrantsAsync(account.GetId(), cancellationToken).ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return new SharedCoinGrantApplyResult(CoinBalances.Of(account), default, 0);
        }

        var before = CoinBalances.Of(account);
        var applied = 0;
        foreach (var grant in pending)
        {
            if (grant.AppliedAt is not null || grant.AccountId != account.GetId() || !Enum.IsDefined(grant.CoinType))
            {
                continue;
            }

            var current = grant.CoinType switch
            {
                CashShopCoinType.WCoinC => account.WCoinC,
                CashShopCoinType.WCoinP => account.WCoinP,
                _ => account.GoblinPoints,
            };
            var next = (long)current + grant.Amount;
            if (next > int.MaxValue)
            {
                continue;
            }

            var clamped = (int)Math.Max(next, 0);
            switch (grant.CoinType)
            {
                case CashShopCoinType.WCoinC:
                    account.WCoinC = clamped;
                    break;
                case CashShopCoinType.WCoinP:
                    account.WCoinP = clamped;
                    break;
                default:
                    account.GoblinPoints = clamped;
                    break;
            }

            grant.AppliedAt = nowUtc;
            applied++;
        }

        if (applied > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var after = CoinBalances.Of(account);
        return new SharedCoinGrantApplyResult(after, after - before, applied);
    }

    /// <summary>
    /// Atomically records and settles a keyed VIP daily grant (<c>vip-daily:{realm}:{canonicalId:N}:{hostDay}</c>)
    /// in a canonical shared <see cref="IPlayerContext"/>.
    /// </summary>
    /// <param name="context">The shared player context.</param>
    /// <param name="loginName">The account login name.</param>
    /// <param name="hostDay">The host-zone day key (<c>yyyy-MM-dd</c>).</param>
    /// <param name="coinType">The coin currency.</param>
    /// <param name="amount">The positive grant amount.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="grantedBy">Optional grant source label.</param>
    /// <param name="reason">Serialized receipt metadata.</param>
    /// <param name="realm">Optional explicit realm identifier; defaults to <see cref="SharedCoinRealm.Current"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outbox outcome, or <c>null</c> when the account does not exist.</returns>
    public static async ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantInContextAsync(
        IPlayerContext context,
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
        ArgumentNullException.ThrowIfNull(context);
        if (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return null;
        }

        var accountId = account.GetId();
        var resolvedRealm = SharedCoinRealm.Resolve(realm);
        var canonicalReference = $"vip-daily:{resolvedRealm}:{accountId:N}:{hostDay}";
        var existing = await context.GetCashShopCoinGrantByReferenceAsync(canonicalReference, cancellationToken).ConfigureAwait(false);
        var wasInserted = false;
        if (existing is null)
        {
            var grant = context.CreateNew<CashShopCoinGrant>();
            grant.AccountId = accountId;
            grant.Reference = canonicalReference;
            grant.CoinType = coinType;
            grant.Amount = amount;
            grant.CreatedAt = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            grant.GrantedBy = grantedBy ?? "VIP";
            grant.Reason = reason;
            if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            wasInserted = true;
        }

        var settled = await ApplyPendingGrantsInContextAsync(context, loginName, nowUtc, cancellationToken).ConfigureAwait(false);
        if (settled is not { } applyResult)
        {
            return null;
        }

        var afterRow = await context.GetCashShopCoinGrantByReferenceAsync(canonicalReference, cancellationToken).ConfigureAwait(false);
        var isApplied = afterRow?.AppliedAt is not null;
        return new SharedDailyOutboxResult(applyResult.Balances, applyResult.AppliedCount, wasInserted, isApplied, !isApplied);
    }

    /// <summary>
    /// Updates an existing realm-local shadow copy of a shared account (e.g. <c>hnmo_s9</c>) after a canonical write
    /// so in-process realm checks match the shared record immediately before the next <c>MirrorAsync</c>.
    /// </summary>
    /// <param name="realmPersistence">The local realm persistence provider.</param>
    /// <param name="sharedPersistence">The resolved shared persistence provider.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="loginName">The canonical login name.</param>
    /// <param name="apply">The field updates to copy onto the shadow account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static async ValueTask SyncMirrorIfPresentAsync(
        IPersistenceContextProvider? realmPersistence,
        ISharedPersistenceContextProvider sharedPersistence,
        GameConfiguration? gameConfiguration,
        string loginName,
        Action<Account> apply,
        CancellationToken cancellationToken = default)
    {
        if (realmPersistence is null
            || gameConfiguration is null
            || ReferenceEquals(realmPersistence, sharedPersistence)
            || (sharedPersistence is PersistenceAdapter adapter && ReferenceEquals(adapter.Inner, realmPersistence)))
        {
            return;
        }

        try
        {
            using var shadowContext = realmPersistence.CreateNewPlayerContext(gameConfiguration);
            if (await shadowContext.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is { } shadow)
            {
                apply(shadow);
                await shadowContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Canonical shared DB write already committed; next-login MirrorAsync reconciles any stale mirror.
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="sharedPersistence"/> resolves to a distinct database
    /// from <paramref name="realmPersistence"/> (e.g., Season 9 using shared <c>hnmo</c>).
    /// </summary>
    /// <param name="realmPersistence">The local realm persistence provider.</param>
    /// <param name="sharedPersistence">The resolved shared persistence provider.</param>
    /// <returns><see langword="true"/> when shared and realm persistence target separate stores.</returns>
    public static bool IsSeparateProvider(IPersistenceContextProvider realmPersistence, ISharedPersistenceContextProvider sharedPersistence)
    {
        ArgumentNullException.ThrowIfNull(realmPersistence);
        ArgumentNullException.ThrowIfNull(sharedPersistence);
        if (ReferenceEquals(realmPersistence, sharedPersistence) || !sharedPersistence.IsSeparateDatabase)
        {
            return false;
        }

        return sharedPersistence is not PersistenceAdapter adapter || !ReferenceEquals(adapter.Inner, realmPersistence);
    }

    private sealed class PersistenceAdapter(IPersistenceContextProvider inner, IHnmoPlayerStateRowBackend? rows, bool isSeparateDatabase) : ISharedPersistenceContextProvider
    {
        internal IPersistenceContextProvider Inner => inner;

        public IHnmoPlayerStateRowBackend? RowBackend => rows;

        public bool IsSeparateDatabase => isSeparateDatabase;

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);
    }
}
