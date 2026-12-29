// <copyright file="MissionCoinGranter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Missions;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.Persistence;

/// <summary>
/// Gives the coins of missions and earned-coin sources as cash shop coin grants, so every grant is in the coins
/// history with its reason, and its reference makes it count once. The game server applies the grant at once
/// when the account is in this game; otherwise when the player opens the cash shop next time.
/// A grant which can't be saved goes on the list of unpaid grants (<see cref="UnpaidCoinGrantStore"/>) and is tried again,
/// so a caller may note its reward as given; only <see cref="GrantOnceAsync"/> leaves that to its caller.
/// </summary>
public static class MissionCoinGranter
{
    /// <summary>
    /// The name in the coins history's "granted by" column.
    /// </summary>
    public const string GrantedBy = "HNMO missions";

    /// <summary>
    /// Gives coins earned in the game (missions, world bosses, the new-player guide, community, guild levels, lucky
    /// number, top races, events, bug reports): nothing while this season's cash shop is off (owner 2026-11-28: a classic
    /// season gives no free coins; only the coins players top up, for VIP, remain). Coins which only change hands (market,
    /// escrow) or come from a top-up use <see cref="GrantAsync"/>.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column; <see cref="GrantedBy"/> by default.</param>
    /// <returns><c>true</c>, if it was given now; <c>false</c>, if not (the cash shop is off, the reference was given already or the account doesn't exist).</returns>
    public static ValueTask<bool> GrantRewardAsync(IGameContext gameContext, CoinGrant grant, string? grantedBy = null)
    {
        return CoinRewardsAllowed(gameContext) ? GrantAsync(gameContext, grant, grantedBy) : ValueTask.FromResult(false);
    }

    /// <summary>
    /// Gives coins earned in the game using persistence directly (e.g. from an admin panel action when no game context is passed).
    /// </summary>
    /// <param name="persistence">The persistence context provider.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column; <see cref="GrantedBy"/> by default.</param>
    /// <returns><c>true</c>, if it was given now; <c>false</c>, if it waits (see <see cref="UnpaidCoinGrantStore"/>), its reference was given already or the account doesn't exist.</returns>
    public static async ValueTask<bool> GrantRewardAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        CoinGrant grant,
        string? grantedBy = null)
    {
        if (grant.Amount <= 0 || !Enum.IsDefined(grant.CoinType) || !CashShopFeaturePlugIn.GivesNewCoins)
        {
            return false;
        }

        var givenBy = grantedBy ?? GrantedBy;
        CoinGrantResult result;
        try
        {
            result = await GrantOnceAsync(persistence, configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, grant, givenBy).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = CoinGrantResult.Failed;
        }

        SettleUnpaid(grant, givenBy, result, null);
        return result == CoinGrantResult.Granted;
    }

    /// <summary>
    /// Whether coins earned in the game are given and shown on this season: its cash shop is on, and not only open to spend
    /// the coins players already have (<see cref="IHubFeatureGate.IsFeatureClosing"/>).
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c>, if they are.</returns>
    public static bool CoinRewardsAllowed(IGameContext? gameContext) =>
        gameContext is not null && CashShopFeaturePlugIn.GetSettings(gameContext) is not null && CashShopFeaturePlugIn.GivesNewCoins;

    /// <summary>
    /// Gives a grant. When the database can't take it, it waits in <see cref="UnpaidCoinGrantStore"/> and is given later, so the
    /// caller doesn't have to try again.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column; <see cref="GrantedBy"/> by default.</param>
    /// <returns><c>true</c>, if it was given now; <c>false</c>, if its reference was given already, the account doesn't exist or it is on the list of unpaid grants.</returns>
    public static async ValueTask<bool> GrantAsync(IGameContext gameContext, CoinGrant grant, string? grantedBy = null)
    {
        var logger = gameContext.LoggerFactory.CreateLogger(typeof(MissionCoinGranter));
        CoinGrantResult result;
        try
        {
            result = await GrantOnceAsync(gameContext, grant, grantedBy).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The coin grant {Reference} for {Login} failed.", grant.Reference, grant.LoginName);
            result = CoinGrantResult.Failed;
        }

        SettleUnpaid(grant, grantedBy ?? GrantedBy, result, logger);
        return result == CoinGrantResult.Granted;
    }

    /// <summary>
    /// Writes a grant on the list of unpaid grants before it is given, for a debt which mustn't get lost when the
    /// program stops in between. <see cref="GrantAsync"/> takes it off the list again.
    /// </summary>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column.</param>
    /// <param name="logger">The logger.</param>
    public static void Owe(CoinGrant grant, string grantedBy, ILogger? logger = null)
    {
        if (grant.Amount > 0 && Enum.IsDefined(grant.CoinType)
            && !UnpaidCoinGrantStore.Current.Add(grant, grantedBy, DateTime.UtcNow))
        {
            logger?.LogError("The unpaid coin grant {Reference} ({Amount} {CoinType} for {Login}) couldn't be written to the disk; it is kept in memory.", grant.Reference, grant.Amount, grant.CoinType, grant.LoginName);
        }
    }

    /// <summary>Tries the unpaid grants again which are due. Stops at the first which fails: the database is likely away.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns>How many were taken off the list.</returns>
    public static async ValueTask<int> RetryUnpaidAsync(IGameContext gameContext, DateTime utcNow)
    {
        var store = UnpaidCoinGrantStore.Current;
        if (!await store.RetryGate.WaitAsync(0).ConfigureAwait(false))
        {
            return 0;
        }

        try
        {
            var logger = gameContext.LoggerFactory.CreateLogger(typeof(MissionCoinGranter));
            var settled = 0;
            foreach (var entry in store.Due(utcNow))
            {
                CoinGrantResult result;
                try
                {
                    result = await GrantOnceAsync(gameContext, entry.ToGrant(), entry.GrantedBy).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "The unpaid coin grant {Reference} for {Login} failed again.", entry.Reference, entry.LoginName);
                    result = CoinGrantResult.Failed;
                }

                if (result == CoinGrantResult.Failed)
                {
                    store.Postpone(entry.Reference, utcNow);
                    break;
                }

                if (result == CoinGrantResult.NoAccount)
                {
                    KeepWithoutAccount(entry.ToGrant(), utcNow, logger);
                    continue;
                }

                SettleUnpaid(entry.ToGrant(), entry.GrantedBy, result, logger);
                settled++;
                logger.LogInformation("The unpaid coin grant {Reference} ({Amount} {CoinType} for {Login}) is settled: {Result}.", entry.Reference, entry.Amount, entry.CoinType, entry.LoginName, result);
            }

            return settled;
        }
        finally
        {
            store.RetryGate.Release();
        }
    }

    /// <summary>
    /// Gives a grant once by its reference, and tells apart why it wasn't given now (K3 SF-3): a delivery which gives coins
    /// leaves only when they are given now or were given before, and keeps waiting when the save failed.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column; <see cref="GrantedBy"/> by default.</param>
    /// <returns>What happened.</returns>
    public static async ValueTask<CoinGrantResult> GrantOnceAsync(IGameContext gameContext, CoinGrant grant, string? grantedBy = null)
    {
        var logger = gameContext.LoggerFactory.CreateLogger(typeof(MissionCoinGranter));
        var result = await GrantOnceAsync(gameContext.PersistenceContextProvider, gameContext.Configuration, logger, grant, grantedBy).ConfigureAwait(false);
        if (result != CoinGrantResult.Granted)
        {
            return result;
        }

        var player = (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .FirstOrDefault(p => string.Equals(p.Account?.LoginName, grant.LoginName, StringComparison.OrdinalIgnoreCase));
        if (player is not null)
        {
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        }

        return CoinGrantResult.Granted;
    }

    /// <summary>
    /// Gives a grant once by its reference, without a running game (e.g. from the admin panel). A player in the game gets the
    /// coins when the cash shop is opened.
    /// </summary>
    /// <param name="persistence">The persistence context provider.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column; <see cref="GrantedBy"/> by default.</param>
    /// <returns>What happened.</returns>
    public static async ValueTask<CoinGrantResult> GrantOnceAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        ILogger logger,
        CoinGrant grant,
        string? grantedBy = null)
    {
        if (grant.Amount <= 0 || !Enum.IsDefined(grant.CoinType))
        {
            return CoinGrantResult.Invalid;
        }

        using (var context = SharedPersistenceResolver.Resolve(persistence).CreateNewPlayerContext(configuration))
        {
            if (await context.GetCashShopCoinGrantByReferenceAsync(grant.Reference).ConfigureAwait(false) is not null)
            {
                return CoinGrantResult.AlreadyGranted;
            }

            if (await context.GetAccountIdByLoginNameAsync(grant.LoginName).ConfigureAwait(false) is not { } accountId)
            {
                return CoinGrantResult.NoAccount;
            }

            var entry = context.CreateNew<CashShopCoinGrant>();
            entry.AccountId = accountId;
            entry.CoinType = grant.CoinType;
            entry.Amount = grant.Amount;
            entry.Reason = grant.Reason;
            entry.Reference = grant.Reference;
            entry.GrantedBy = grantedBy ?? GrantedBy;
            entry.CreatedAt = DateTime.UtcNow;
            try
            {
                if (!await context.SaveChangesAsync().ConfigureAwait(false))
                {
                    logger.LogWarning("The coin grant {Reference} for {Login} wasn't saved.", grant.Reference, grant.LoginName);
                    return CoinGrantResult.Failed;
                }
            }
            catch (Exception ex)
            {
                // The unique reference refuses a second grant which raced this one: the grant is there, once. Any other
                // error (or an answer lost) is read back by the reference with a context of its own.
                logger.LogWarning(ex, "The coin grant {Reference} for {Login} wasn't saved.", grant.Reference, grant.LoginName);
                return await IsGrantedAsync(persistence, configuration, logger, grant.Reference).ConfigureAwait(false) == true ? CoinGrantResult.AlreadyGranted : CoinGrantResult.Failed;
            }
        }

        return CoinGrantResult.Granted;
    }

    /// <summary>Puts a failed grant on the list of unpaid grants; takes one off which is given.</summary>
    private static void SettleUnpaid(CoinGrant grant, string grantedBy, CoinGrantResult result, ILogger? logger)
    {
        if (result == CoinGrantResult.Failed)
        {
            Owe(grant, grantedBy, logger);
            return;
        }

        if (result == CoinGrantResult.NoAccount)
        {
            KeepWithoutAccount(grant, DateTime.UtcNow, logger);
            return;
        }

        UnpaidCoinGrantStore.Current.Remove(grant.Reference);
    }

    /// <summary>Tells the host about a grant without an account. One which was owed before stays on the list.</summary>
    private static void KeepWithoutAccount(CoinGrant grant, DateTime utcNow, ILogger? logger)
    {
        if (UnpaidCoinGrantStore.Current.KeepWithoutAccount(grant.Reference, utcNow))
        {
            logger?.LogError("The unpaid coin grant {Reference} ({Amount} {CoinType}) finds no account {Login}. It is kept and tried again once a day.", grant.Reference, grant.Amount, grant.CoinType, grant.LoginName);
        }
        else
        {
            logger?.LogWarning("The coin grant {Reference} ({Amount} {CoinType}) has no account {Login}; nothing is given.", grant.Reference, grant.Amount, grant.CoinType, grant.LoginName);
        }
    }

    private static async ValueTask<bool?> IsGrantedAsync(IPersistenceContextProvider persistence, GameConfiguration configuration, ILogger logger, string reference)
    {
        try
        {
            using var check = SharedPersistenceResolver.Resolve(persistence).CreateNewPlayerContext(configuration);
            return await check.GetCashShopCoinGrantByReferenceAsync(reference).ConfigureAwait(false) is not null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The coin grant {Reference} couldn't be read back.", reference);
            return null;
        }
    }
}
