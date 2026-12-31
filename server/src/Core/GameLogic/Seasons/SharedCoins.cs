// <copyright file="SharedCoins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using HNMO.GameLogic.Limits;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Uses the shared store of the accounts, if this realm has one. Season 6 owns the coins, so it has none.</summary>
public sealed class SharedCoins : ISharedCoins
{
    /// <summary>Gets the instance.</summary>
    public static SharedCoins Instance { get; } = new();

    /// <inheritdoc />
    public async ValueTask<bool?> SaveAsync(Player player, Func<ValueTask<bool>> save)
    {
        switch (GetStore(player))
        {
            case null:
                return await save().ConfigureAwait(false);
            case ICoordinatedSharedCoinStore store:
                if (!TryGetKnownBaseline(player, out _))
                {
                    player.Logger.LogError(
                        "Refusing shared coin save for {Login} because no starting coin baseline is recorded.",
                        player.Account!.LoginName);
                    return false;
                }

                var isSaved = await SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync(store, player).ConfigureAwait(false);
                return !isSaved && player.SavesDisabled ? null : isSaved;
            case { } store:
                return await RefuseOrSaveWithoutCoinsAsync(store, player, save).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ApplyGrantsAsync(Player player)
    {
        if (GetStore(player) is { } store)
        {
            try
            {
                await SeasonSharedAccounts.ApplyPendingGrantsAsync(store, player, player.GameContext.Clock.UtcNow).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The grants still wait then, and the player goes on.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                player.Logger.LogWarning(ex, "The shared coins couldn't be reached.");
            }
        }
    }

    /// <summary>Gets the store. Bots, templates and accounts without a name share nothing.</summary>
    private static ISharedAccountStore? GetStore(Player player)
        => player.Account is { IsBot: false, IsTemplate: false, LoginName.Length: > 0 } && !player.IsTemplatePlayer ? SharedAccountStore.Current : null;

    /// <summary>Gets whether <paramref name="player"/> has a recorded starting coin baseline for its current account.</summary>
    private static bool TryGetKnownBaseline(Player player, out CoinBalances baseline)
    {
        var account = player.Account!;
        if (!player.HasKnownCoinBaseline)
        {
            baseline = default;
            return false;
        }

        return SharedCoinCoordinator.TryGetBaseline(account, out baseline);
    }

    /// <summary>
    /// Refuses any shared-coin balance change (or any save with no recorded starting coin baseline) on stores that do not
    /// support two-phase commit with a durable recovery note; allows saving non-coin character progress when the coin delta is zero.
    /// </summary>
    private static async ValueTask<bool?> RefuseOrSaveWithoutCoinsAsync(ISharedAccountStore store, Player player, Func<ValueTask<bool>> save)
    {
        var account = player.Account!;
        if (!TryGetKnownBaseline(player, out var baseline))
        {
            player.Logger.LogError(
                "Refusing save for {Login} because no starting coin baseline is recorded (store {StoreType}).",
                account.LoginName,
                store.GetType().Name);
            return false;
        }

        var delta = CoinBalances.Of(account) - baseline;
        if (!delta.IsZero)
        {
            player.Logger.LogError(
                "Refusing shared coin change for {Login} because store {StoreType} does not support two-phase commit with a durable recovery note.",
                account.LoginName,
                store.GetType().Name);
            return false;
        }

        return await save().ConfigureAwait(false);
    }
}
