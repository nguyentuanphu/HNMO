// <copyright file="ItemPickupHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Lets a character without a client take what lies around it.</summary>
/// <remarks>
/// What can't be taken, because the bag is full or because it belongs to somebody else, is left out for a while. So is what can't be
/// reached. Unconfirmed: the nearest one comes first.
/// </remarks>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
/// <param name="movementHandler">Lets the player walk; without it, only what is in reach is taken.</param>
public sealed class ItemPickupHandler(OfflinePlayer player, IMuHelperSettings? config, MovementHandler? movementHandler = null)
{
    private const int MaximumWalks = 3;
    private const double SurvivalLootHealthPercent = 35.0;

    private static readonly TimeSpan IgnoreTime = TimeSpan.FromSeconds(30);

    /// <summary>Chaos; Bless, Soul, Life, Creation, Guardian, Gemstone and Harmony.</summary>
    private static readonly HashSet<(byte Group, short Number)> Jewels = [(12, 15), (14, 13), (14, 14), (14, 16), (14, 22), (14, 31), (14, 41), (14, 42)];

    private readonly PickupItemAction _action = new();
    private readonly Dictionary<MapDrop, DateTime> _ignored = [];
    private (MapDrop? Drop, int Count) _walks;

    /// <summary>Takes everything in reach, and goes to the nearest other one.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PickupItemsAsync()
    {
        if (config is not { ObtainRange: > 0 } settings || player.CurrentMap is not { } map)
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        foreach (var old in this._ignored.Where(x => x.Value <= now || map.GetDrop(x.Key.Id) != x.Key).Select(x => x.Key).ToList())
        {
            this._ignored.Remove(old);
        }

        var drops = map.GetDropsInRange(player.Position, settings.ObtainRange)
            .Where(x => !this._ignored.ContainsKey(x) && (x is not DroppedMoney || this.CanTakeMoney()) && this.IsWanted(settings, x))
            .OrderBy(x => player.Position.EuclideanDistanceTo(x.Position))
            .ToLookup(x => PickupRules.IsInReach(player.Position, x.Position));
        foreach (var drop in drops[true])
        {
            await this._action.PickupItemAsync(player, drop.Id).ConfigureAwait(false);
            if (map.GetDrop(drop.Id) == drop)
            {
                this._ignored[drop] = now + IgnoreTime;
            }
        }

        if (movementHandler is null || player.IsWalking || IsLowHealth(player) || drops[false].FirstOrDefault() is not { } far)
        {
            return;
        }

        this._walks = (far, this._walks.Drop == far ? this._walks.Count + 1 : 1);
        if (this._walks.Count > MaximumWalks)
        {
            this._ignored[far] = now + IgnoreTime;
            return;
        }

        await movementHandler.WalkToPositionAsync(far.Position).ConfigureAwait(false);
    }

    /// <summary>Determines whether an item counts as a jewel.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool IsJewel(ItemDefinition definition) => Jewels.Contains((definition.Group, definition.Number));

    private static bool IsLowHealth(Player player)
    {
        if (player.Attributes is not { } attributes)
        {
            return false;
        }

        var maximumHealth = attributes[Stats.MaximumHealth];
        return maximumHealth > 0f && (double)attributes[Stats.CurrentHealth] * 100.0 < (double)maximumHealth * SurvivalLootHealthPercent;
    }

    /// <summary>The money of a party is shared, so others can have room for it.</summary>
    private bool CanTakeMoney() => player.Party is not null || player.Money < player.MaximumMoney;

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
