// <copyright file="CastleSiegeRewardDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Creates participant reward items and queues rewards which cannot be delivered immediately.
/// </summary>
internal static class CastleSiegeRewardDelivery
{
    /// <summary>
    /// Tries to add a configured reward item to a player's inventory.
    /// </summary>
    /// <param name="player">The rewarded player.</param>
    /// <param name="rewardDefinition">The reward item definition.</param>
    /// <returns><c>true</c> when the item was added; otherwise, <c>false</c>.</returns>
    internal static async ValueTask<bool> TryAddToInventoryAsync(Player player, ItemDefinition rewardDefinition)
    {
        if (player.Inventory is null || !rewardDefinition.IsActive)
        {
            return false;
        }

        if (player.BackupInventory is not null)
        {
            // An open trade or crafting dialog brings the bag and the money back to its backup when it's cancelled,
            // and a reward given now would be gone: it waits.
            return false;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = rewardDefinition;
        item.Durability = item.IsStackable() ? 1 : rewardDefinition.Durability;
        if (await player.Inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.CastleSiege, "Castle siege reward", player);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(
                    plugIn => plugIn.ItemAppearAsync(item))
                .ConfigureAwait(false);
            return true;
        }

        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        return false;
    }

    /// <summary>
    /// Queues a reward for delivery when the character next enters the game.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="characterIds">The persistent character identifiers.</param>
    /// <param name="rewardDefinition">The reward item definition.</param>
    /// <returns>A task that represents the asynchronous queue operation.</returns>
    internal static async ValueTask QueueAsync(
        IGameContext gameContext,
        IReadOnlyCollection<Guid> characterIds,
        ItemDefinition rewardDefinition)
    {
        if (characterIds.Count == 0 || !rewardDefinition.IsActive)
        {
            return;
        }

        using var persistenceContext = gameContext.PersistenceContextProvider.CreateNewTypedContext(
            typeof(CastleSiegePendingReward),
            false,
            gameContext.Configuration);
        foreach (var characterId in characterIds)
        {
            var pendingReward = persistenceContext.CreateNew<CastleSiegePendingReward>();
            pendingReward.CharacterId = characterId;
            pendingReward.ItemDefinitionId = rewardDefinition.GetId();
        }

        await persistenceContext.SaveChangesAsync().ConfigureAwait(false);
    }
}
