// <copyright file="CastleSiegePendingRewardPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>Gives a player who comes into the world the rewards of the castle siege which couldn't be given before.</summary>
/// <remarks>Missing: the identifier of the original plug-in, so this one is new. It runs in all realms, as before.</remarks>
[Guid("5E0C9D71-3A4B-4F86-B2D7-91C6A8E35F20")]
[PlugIn]
public class CastleSiegePendingRewardPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: what doesn't fit into the bag, or isn't known any more, waits further.</remarks>
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
        => previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld
            ? player.RunPersistenceExclusiveAsync(() => GiveAsync(player))
            : default;

    /// <summary>Gives a player the stored rewards for which there is room.</summary>
    /// <param name="player">The player. Its data must be used exclusively.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask GiveAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        var game = player.GameContext;
        using var storage = game.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, game.Configuration);
        foreach (var reward in (await storage.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false)).Where(x => x.CharacterId == character.Id).ToList())
        {
            if (game.Configuration.Items.FirstOrDefault(x => x.GetId() == reward.ItemDefinitionId) is not { } definition
                || new TemporaryItem { Definition = definition, Durability = Math.Max((byte)1, definition.Durability) } is not { } template
                || player.Inventory is not { } inventory
                || inventory.CheckInvSpace(template) is null)
            {
                continue;
            }

            // It's given only after it's gone from the list, so nobody gets it twice.
            await storage.DeleteAsync(reward).ConfigureAwait(false);
            if (!await storage.SaveChangesAsync().ConfigureAwait(false))
            {
                return;
            }

            var item = player.CreateStoredItem(template);
            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
        }
    }
}
