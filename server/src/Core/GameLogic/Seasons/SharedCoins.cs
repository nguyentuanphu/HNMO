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
                var isSaved = await SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync(store, player).ConfigureAwait(false);
                return !isSaved && player.SavesDisabled ? null : isSaved;
            case { } store:
                return await SaveAfterSyncAsync(store, player, save).ConfigureAwait(false);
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

    /// <summary>The way for a store which can't prepare a change: it's sent first, and taken back if the save certainly fails.</summary>
    /// <remarks>If the change can't be sent, nothing is saved, so that the coins and the rest of the player always stay together.</remarks>
    private static async ValueTask<bool?> SaveAfterSyncAsync(ISharedAccountStore store, Player player, Func<ValueTask<bool>> save)
    {
        var account = player.Account!;
        if (await SeasonSharedAccounts.TrySyncCoinsAsync(store, account).ConfigureAwait(false) is not { } receipt)
        {
            var delta = CoinBalances.Of(account) - SharedCoinCoordinator.EnsureBaseline(account);
            if (!delta.IsZero)
            {
                return false;
            }

            player.Logger.LogWarning("The shared coins couldn't be reached; saving character progress without coin changes.");
            return await save().ConfigureAwait(false);
        }

        var isSaved = false;
        try
        {
            isSaved = await save().ConfigureAwait(false);
        }
        catch (PersistenceConflictException)
        {
            await SeasonSharedAccounts.UndoCoinSyncAsync(store, account, receipt).ConfigureAwait(false);
            throw;
        }

        if (!isSaved)
        {
            await SeasonSharedAccounts.UndoCoinSyncAsync(store, account, receipt).ConfigureAwait(false);
        }

        return isSaved;
    }
}
