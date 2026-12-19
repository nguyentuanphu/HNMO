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
    /// <returns><c>true</c>, if it was given now; <c>false</c>, if its reference was given already or the account doesn't exist.</returns>
    public static async ValueTask<bool> GrantRewardAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        CoinGrant grant,
        string? grantedBy = null)
    {
        if (grant.Amount <= 0 || !Enum.IsDefined(grant.CoinType))
        {
            return false;
        }

        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await context.GetCashShopCoinGrantByReferenceAsync(grant.Reference).ConfigureAwait(false) is not null)
        {
            return false;
        }

        if (await context.GetAccountIdByLoginNameAsync(grant.LoginName).ConfigureAwait(false) is not { } accountId)
        {
            return false;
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
            return await context.SaveChangesAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Whether coins earned in the game are given and shown on this season (its cash shop is on).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c>, if they are.</returns>
    public static bool CoinRewardsAllowed(IGameContext? gameContext) =>
        gameContext is not null && CashShopFeaturePlugIn.GetSettings(gameContext) is not null;

    /// <summary>
    /// Gives a grant.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="grant">The grant.</param>
    /// <param name="grantedBy">The name in the coins history's "granted by" column; <see cref="GrantedBy"/> by default.</param>
    /// <returns><c>true</c>, if it was given now; <c>false</c>, if its reference was given already or the account doesn't exist.</returns>
    public static async ValueTask<bool> GrantAsync(IGameContext gameContext, CoinGrant grant, string? grantedBy = null)
        => await GrantOnceAsync(gameContext, grant, grantedBy).ConfigureAwait(false) == CoinGrantResult.Granted;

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
        if (grant.Amount <= 0 || !Enum.IsDefined(grant.CoinType))
        {
            return CoinGrantResult.Invalid;
        }

        using (var context = SharedPersistenceResolver.Resolve(gameContext.PersistenceContextProvider).CreateNewPlayerContext(gameContext.Configuration))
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
                    gameContext.LoggerFactory.CreateLogger(typeof(MissionCoinGranter)).LogWarning("The coin grant {Reference} for {Login} wasn't saved.", grant.Reference, grant.LoginName);
                    return CoinGrantResult.Failed;
                }
            }
            catch (Exception ex)
            {
                // The unique reference refuses a second grant which raced this one: the grant is there, once. Any other
                // error (or an answer lost) is read back by the reference with a context of its own.
                gameContext.LoggerFactory.CreateLogger(typeof(MissionCoinGranter)).LogWarning(ex, "The coin grant {Reference} for {Login} wasn't saved.", grant.Reference, grant.LoginName);
                return await IsGrantedAsync(gameContext, grant.Reference).ConfigureAwait(false) == true ? CoinGrantResult.AlreadyGranted : CoinGrantResult.Failed;
            }
        }

        var player = (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .FirstOrDefault(p => string.Equals(p.Account?.LoginName, grant.LoginName, StringComparison.OrdinalIgnoreCase));
        if (player is not null)
        {
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
        }

        return CoinGrantResult.Granted;
    }

    private static async ValueTask<bool?> IsGrantedAsync(IGameContext gameContext, string reference)
    {
        try
        {
            using var check = SharedPersistenceResolver.Resolve(gameContext.PersistenceContextProvider).CreateNewPlayerContext(gameContext.Configuration);
            return await check.GetCashShopCoinGrantByReferenceAsync(reference).ConfigureAwait(false) is not null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            gameContext.LoggerFactory.CreateLogger(typeof(MissionCoinGranter)).LogWarning(ex, "The coin grant {Reference} couldn't be read back.", reference);
            return null;
        }
    }
}
