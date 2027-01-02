// <copyright file="ClosedForPlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Persistence;

/// <summary>
/// Which functions being closed (<see cref="IHubFeatureGate.IsFeatureClosing"/>) a player doesn't see any more. A player
/// who still has coins, goods or a contract in one keeps its button, because that is the way to get them back.
/// </summary>
public static class ClosedForPlayer
{
    /// <summary>The name of the cash shop; it has a flag of its own in the client's state, the others are windows.</summary>
    public const string CashShop = "cashShop";

    /// <summary>The name of the market's window.</summary>
    public const string Market = "market";

    /// <summary>The name of the escrow window.</summary>
    public const string Escrow = "escrow";

    /// <summary>Lists what is hidden from a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The names; empty while nothing is being closed.</returns>
    public static async ValueTask<IReadOnlySet<string>> HiddenAsync(Player player)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        if (player.Account is not { LoginName: { Length: > 0 } login } account)
        {
            return hidden;
        }

        if (CashShopFeaturePlugIn.IsClosing && !await HasCoinsOrStoredItemsAsync(player, account).ConfigureAwait(false))
        {
            hidden.Add(CashShop);
        }

        var market = MarketPlugIn.Get(player.GameContext);
        if ((MarketPlugIn.IsClosing || market?.IsClosingForCurrentRealm == true) && (market is null || !HasSomethingIn(market.GetEngine(), login)))
        {
            hidden.Add(Market);
        }

        var escrow = EscrowContractsPlugIn.Get(player.GameContext);
        if ((EscrowContractsPlugIn.IsClosing || escrow?.IsClosingForCurrentRealm == true) && escrow?.HasSomethingFor(login) != true)
        {
            hidden.Add(Escrow);
        }

        return hidden;
    }

    /// <summary>Whether an account has a listing, an item to collect or a payout in the market.</summary>
    /// <param name="engine">The market.</param>
    /// <param name="login">The login name.</param>
    /// <returns><c>true</c>, if it has.</returns>
    public static bool HasSomethingIn(MarketEngine engine, string login)
        => engine.Store.Read(data => data.Listings.Any(l => IsSame(l.SellerLogin, login)))
           || engine.PeekDeliveries(login).Count > 0
           || engine.PeekZenPayouts(login).Count > 0
           || engine.PeekPendingCoinPayouts(login).Count > 0;

    private static async ValueTask<bool> HasCoinsOrStoredItemsAsync(Player player, DataModel.Entities.Account account)
    {
        try
        {
            return await player.RunPersistenceExclusiveAsync(async () =>
            {
                // Coins which were given while the player was away count too, e.g. from a sale in the market.
                await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
                return Enum.GetValues<CashShopCoinType>().Any(type => account.GetCashShopCoins(type) > 0)
                    || (await player.PersistenceContext.GetCashShopStorageItemsAsync(account.GetId()).ConfigureAwait(false)).Any();
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Better one button too many than a player who can't reach what is theirs.
            player.Logger.LogWarning(ex, "Couldn't read whether {player} still has something in the cash shop; its button stays.", player);
            return true;
        }
    }

    private static bool IsSame(string? first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
