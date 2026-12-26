// <copyright file="CashShopCoinService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Shows and grants the cash shop coins of accounts.
/// </summary>
/// <remarks>
/// The coins are never changed directly, because the game server may hold the account in memory.
/// Instead, a <see cref="CashShopCoinGrant"/> is added, which the game server applies.
/// </remarks>
public class CashShopCoinService
{
    /// <summary>
    /// The maximum number of grants which are shown in a summary.
    /// </summary>
    internal const int SummaryGrantCount = 50;

    private const int MaximumSetAttempts = 3;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> BalanceGates = new(StringComparer.OrdinalIgnoreCase);

    private readonly IPersistenceContextProvider? _persistenceContextProvider;
    private readonly ISharedPersistenceContextProvider? _sharedPersistence;
    private readonly IDataSource<GameConfiguration>? _gameConfigurationSource;

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopCoinService"/> class.
    /// </summary>
    /// <param name="persistenceContextProvider">The persistence context provider (optional when <paramref name="sharedPersistence"/> is supplied for world-free shared mode).</param>
    /// <param name="gameConfigurationSource">The game configuration source (optional when <paramref name="sharedPersistence"/> is supplied for world-free shared mode).</param>
    /// <param name="sharedPersistence">Optional shared-account database provider (<c>hnmo</c>).</param>
    public CashShopCoinService(
        IPersistenceContextProvider? persistenceContextProvider,
        IDataSource<GameConfiguration>? gameConfigurationSource,
        ISharedPersistenceContextProvider? sharedPersistence = null)
    {
        this._persistenceContextProvider = persistenceContextProvider;
        this._sharedPersistence = sharedPersistence;
        this._gameConfigurationSource = gameConfigurationSource;
    }

    /// <summary>
    /// Creates a <see cref="CashShopCoinService"/> bound exclusively to a shared account provider without requiring a seeded world <see cref="GameConfiguration"/>.
    /// </summary>
    /// <param name="sharedPersistence">The shared persistence context provider.</param>
    /// <returns>The world-free <see cref="CashShopCoinService"/>.</returns>
    public static CashShopCoinService CreateSharedOnly(ISharedPersistenceContextProvider sharedPersistence)
    {
        ArgumentNullException.ThrowIfNull(sharedPersistence);
        return new CashShopCoinService(null, null, sharedPersistence);
    }

    /// <summary>
    /// Gets the cash shop coins of an account.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The coins of the account; <c>null</c>, if the account doesn't exist.</returns>
    public async ValueTask<CashShopCoinSummary?> GetSummaryAsync(string loginName, CancellationToken cancellationToken = default)
    {
        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        if (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { IsBot: false } account)
        {
            return null;
        }

        var grants = await context.GetLatestCashShopCoinGrantsAsync(account.GetId(), SummaryGrantCount, cancellationToken).ConfigureAwait(false);
        return new CashShopCoinSummary(
            account.LoginName,
            account.WCoinC,
            account.WCoinP,
            account.GoblinPoints,
            grants.Select(CashShopCoinGrantInfo.From).ToList());
    }

    /// <summary>
    /// Grants cash shop coins to an account.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="coinType">The type of the granted coins.</param>
    /// <param name="amount">The amount. A negative amount takes coins, but not below zero.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="reference">The optional reference of the granting system, which can only be granted once.</param>
    /// <param name="grantedBy">The name of the administrator or API client which grants the coins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status, and the created grant or the existing grant with the same reference.</returns>
    public async ValueTask<(CashShopCoinGrantStatus Status, CashShopCoinGrantInfo? Grant)> GrantAsync(
        string loginName,
        CashShopCoinType coinType,
        int amount,
        string? reason,
        string? reference,
        string? grantedBy,
        CancellationToken cancellationToken = default)
    {
        // The game server couldn't apply a grant of an unknown coin type, and it would stay pending.
        if (!Enum.IsDefined(coinType))
        {
            throw new ArgumentOutOfRangeException(nameof(coinType), coinType, "The coin type is unknown.");
        }

        if (amount == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "The grant amount must not be zero.");
        }

        reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        if (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { IsBot: false } account)
        {
            return (CashShopCoinGrantStatus.AccountNotFound, null);
        }

        var accountId = account.GetId();
        if (reference is not null && await this.GetExistingGrantAsync(reference, accountId, coinType, amount, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        CashShopCoinGrant grant;
        try
        {
            grant = await SaveNewGrantAsync(context, accountId, coinType, amount, reason, reference, grantedBy, cancellationToken).ConfigureAwait(false);
        }
        catch when (reference is not null)
        {
            // Another request may have granted the same reference between the check above and this
            // save, in which case the unique reference rejects this one.
            if (await this.GetExistingGrantAsync(reference, accountId, coinType, amount, cancellationToken).ConfigureAwait(false) is { } concurrent)
            {
                return concurrent;
            }

            throw;
        }

        return (CashShopCoinGrantStatus.Created, CashShopCoinGrantInfo.From(grant));
    }

    /// <summary>
    /// Sets the balance of a coin type of an account, by granting the difference to the saved balance and the pending grants.
    /// </summary>
    /// <remarks>
    /// When the player spends coins between the calculation and the time the game server applies the grant,
    /// the balance ends up lower by that amount; it never goes below zero.
    /// Calculation and grant are one step: two changes at the same moment don't both add their difference, and a top-up
    /// which arrives in between is added to the new balance.
    /// </remarks>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="balance">The new balance, zero or more.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="grantedBy">The name of the administrator.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The status of the grant and its amount; the status is <c>null</c> when the balance is already the requested one,
    /// so no grant was created.
    /// </returns>
    public async ValueTask<(CashShopCoinGrantStatus? Status, int Amount)> SetBalanceAsync(
        string loginName,
        CashShopCoinType coinType,
        int balance,
        string? reason,
        string? grantedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(balance);
        if (!Enum.IsDefined(coinType))
        {
            throw new ArgumentOutOfRangeException(nameof(coinType), coinType, "The coin type is unknown.");
        }

        // The gate covers this process, the serializable transaction another one which uses the same database.
        var gate = BalanceGates.GetOrAdd(loginName, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await this.SetBalanceOnceAsync(loginName, coinType, balance, reason, grantedBy, cancellationToken).ConfigureAwait(false);
                }
                catch (PersistenceConflictException) when (attempt < MaximumSetAttempts)
                {
                    // Nothing was saved. Calculate again with the values which are saved now.
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    internal async ValueTask<(Guid AccountId, CashShopCoinGrantInfo Grant)?> FindGrantByReferenceAsync(string reference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.GetCashShopCoinGrantByReferenceAsync(reference.Trim(), cancellationToken).ConfigureAwait(false) is { } grant
            ? (grant.AccountId, CashShopCoinGrantInfo.From(grant))
            : null;
    }

    internal async ValueTask<Guid?> GetAccountIdAsync(string loginName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.GetAccountByLoginNameAsync(loginName.Trim(), cancellationToken).ConfigureAwait(false) is { IsBot: false } account
            ? account.GetId()
            : null;
    }

    private static int GetBalance(Account account, CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => account.WCoinC,
        CashShopCoinType.WCoinP => account.WCoinP,
        _ => account.GoblinPoints,
    };

    private static async ValueTask<CashShopCoinGrant> SaveNewGrantAsync(IPlayerContext context, Guid accountId, CashShopCoinType coinType, int amount, string? reason, string? reference, string? grantedBy, CancellationToken cancellationToken)
    {
        var grant = context.CreateNew<CashShopCoinGrant>();
        grant.AccountId = accountId;
        grant.CoinType = coinType;
        grant.Amount = amount;
        grant.Reason = reason;
        grant.Reference = reference;
        grant.GrantedBy = grantedBy;
        grant.CreatedAt = DateTime.UtcNow;
        if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            // Never report coins as granted when they weren't saved.
            throw new HostVisibleException(AdminOperationException.L("The coin grant wasn't saved.", "Chưa lưu được lượt cộng xu."));
        }

        return grant;
    }

    private async ValueTask<(CashShopCoinGrantStatus? Status, int Amount)> SetBalanceOnceAsync(string loginName, CashShopCoinType coinType, int balance, string? reason, string? grantedBy, CancellationToken cancellationToken)
    {
        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        if (context is IConfigurationEditContext editContext)
        {
            // Balance and pending grants are read as of one moment, also while the game server applies a grant.
            await editContext.BeginConfigurationEditAsync(cancellationToken).ConfigureAwait(false);
        }

        if (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { IsBot: false } account)
        {
            return (CashShopCoinGrantStatus.AccountNotFound, 0);
        }

        var accountId = account.GetId();
        var pending = await context.GetPendingCashShopCoinGrantsAsync(accountId, cancellationToken).ConfigureAwait(false);
        var expected = GetBalance(account, coinType) + pending.Where(g => g.CoinType == coinType).Sum(g => (long)g.Amount);

        // The pending grants are applied one after the other and none goes below zero; the expected balance doesn't either.
        var amount = (int)Math.Clamp(balance - Math.Max(0, expected), int.MinValue, int.MaxValue);
        if (amount == 0)
        {
            return (null, 0);
        }

        await SaveNewGrantAsync(context, accountId, coinType, amount, reason, null, grantedBy, cancellationToken).ConfigureAwait(false);
        return (CashShopCoinGrantStatus.Created, amount);
    }

    private async ValueTask<(CashShopCoinGrantStatus Status, CashShopCoinGrantInfo? Grant)?> GetExistingGrantAsync(string reference, Guid accountId, CashShopCoinType coinType, int amount, CancellationToken cancellationToken)
    {
        using var context = await this.CreateContextAsync(cancellationToken).ConfigureAwait(false);
        if (await context.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false) is not { } grant)
        {
            return null;
        }

        if (grant.AccountId != accountId)
        {
            return (CashShopCoinGrantStatus.ReferenceUsedByOtherAccount, null);
        }

        if (grant.CoinType != coinType || grant.Amount != amount)
        {
            return (CashShopCoinGrantStatus.ReferenceConflict, CashShopCoinGrantInfo.From(grant));
        }

        return (CashShopCoinGrantStatus.AlreadyGranted, CashShopCoinGrantInfo.From(grant));
    }

    private async ValueTask<IPlayerContext> CreateContextAsync(CancellationToken cancellationToken)
    {
        if (this._gameConfigurationSource is null)
        {
            if (this._sharedPersistence is null)
            {
                throw new InvalidOperationException("Neither a shared persistence provider nor a world GameConfiguration source is available.");
            }

            return this._sharedPersistence.CreateSharedPlayerContext(null);
        }

        GameConfiguration? gameConfiguration;
        try
        {
            gameConfiguration = await this._gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        }
        catch (OwnerNotFoundException) when (this._sharedPersistence is not null)
        {
            // Standalone Shared Host mode runs without a seeded world GameConfiguration.
            return this._sharedPersistence.CreateSharedPlayerContext(null);
        }

        if (this._persistenceContextProvider is null)
        {
            if (this._sharedPersistence is null)
            {
                throw new InvalidOperationException("Neither a shared persistence provider nor a local persistence provider is available.");
            }

            return this._sharedPersistence.CreateSharedPlayerContext(gameConfiguration);
        }

        return SharedPersistenceResolver.Resolve(this._persistenceContextProvider, this._sharedPersistence).CreateSharedPlayerContext(gameConfiguration);
    }
}
