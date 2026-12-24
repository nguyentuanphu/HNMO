// <copyright file="ItemPickupHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Lets a character without a client take what lies around it.</summary>
/// <remarks>
/// Unconfirmed: the nearest one comes first; what belongs to somebody else is left out until it's free; while
/// the bag is full, money is still taken.
/// </remarks>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
/// <param name="movementHandler">Lets the player walk; without it, only what is in reach is taken.</param>
public sealed class ItemPickupHandler(OfflinePlayer player, IMuHelperSettings? config, MovementHandler? movementHandler = null)
{
    private static readonly TimeSpan FullBagPause = TimeSpan.FromSeconds(10);

    /// <summary>Chaos; Bless, Soul, Life, Creation, Guardian, Gemstone and Harmony.</summary>
    private static readonly HashSet<(byte Group, short Number)> Jewels = [(12, 15), (14, 13), (14, 14), (14, 16), (14, 22), (14, 31), (14, 41), (14, 42)];

    private readonly PickupItemAction _action = new();
    private readonly HashSet<MapDrop> _failed = [];
    private DateTime _nextItem;

    /// <summary>Takes one drop, or goes to it.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PickupItemsAsync()
    {
        if (config is not { ObtainRange: > 0 } settings || player.CurrentMap is not { } map)
        {
            return;
        }

        this._failed.RemoveWhere(x => map.GetDrop(x.Id) != x);
        var canTakeItems = player.GameContext.Clock.UtcNow >= this._nextItem;
        var drop = map.GetDropsInRange(player.Position, settings.ObtainRange)
            .Where(x => !this._failed.Contains(x) && x.Owners?.Contains(player) is not false && (canTakeItems || x is DroppedMoney) && this.IsWanted(settings, x))
            .MinBy(x => player.Position.EuclideanDistanceTo(x.Position));
        if (drop is null)
        {
            return;
        }

        if (!PickupRules.IsInReach(player.Position, drop.Position))
        {
            if (!player.IsWalking && movementHandler is not null)
            {
                await movementHandler.WalkToPositionAsync(drop.Position).ConfigureAwait(false);
            }

            return;
        }

        await this._action.PickupItemAsync(player, drop.Id).ConfigureAwait(false);
        if (map.GetDrop(drop.Id) != drop)
        {
            return;
        }

        this._failed.Add(drop);
        if (drop is DroppedItem { Item: var item } && player.Inventory?.CheckInvSpace(item) is null)
        {
            this._nextItem = player.GameContext.Clock.UtcNow + FullBagPause;
        }
    }

    /// <summary>Determines whether an item counts as a jewel.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool IsJewel(ItemDefinition definition) => Jewels.Contains((definition.Group, definition.Number));

    private bool IsWanted(IMuHelperSettings settings, MapDrop drop)
    {
        if (settings.PickAllItems)
        {
            return true;
        }

        if (player is BotPlayer { CurrentMiniGame: { } game } && drop is DroppedItem { Item: var weapon } && game.IsQuestItem(weapon))
        {
            return true;
        }

        if (settings.PickUpgradeItems
            && player is BotPlayer bot
            && drop is DroppedItem { Item: var upgrade }
            && (BotEquipmentHandler.IsUpgradeFor(bot, upgrade) || BotJewelHandler.WantsJewel(bot, upgrade) || BotChaosMachineHandler.WantsPiece(bot, upgrade) || BotSkillHandler.WantsSkillItem(bot, upgrade)))
        {
            return true;
        }

        if (!settings.PickSelectItems)
        {
            return false;
        }

        if (drop is not DroppedItem { Item: { Definition: { } definition } item })
        {
            return drop is DroppedMoney && settings.PickZen;
        }

        var facts = new ItemFacts(item, player.GameContext.ItemStatSettings);
        return (settings.PickJewel && IsJewel(definition))
            || (settings.PickExcellent && facts.IsExcellent)
            || (settings.PickAncient && facts.IsAncient)
            || (settings.PickExtraItems && settings.ExtraItemNames.Any(x => definition.Name.ToString()?.Contains(x, StringComparison.OrdinalIgnoreCase) is true));
    }
}
