// <copyright file="BotEquipmentHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Lets bots wear the better ones of the items which they find.</summary>
/// <remarks>
/// Unconfirmed: an item is worth its drop level and three per level, like in the formula of the requirements, 25 more if it's excellent,
/// 30 more if it's ancient, and one per level of its option and for luck. A bot keeps the kind of weapon of its build, wears no pets and no
/// rings which transform it, and changes between bow and crossbow only with free hands. What it takes off stays in its bag.
/// </remarks>
public static class BotEquipmentHandler
{
    private const int ExcellentValue = 25;
    private const int AncientValue = 30;
    private const int ValuePerLevel = 3;

    private static readonly MoveItemAction Move = new();

    /// <summary>Determines whether a bot would wear an item instead of what it wears now.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it's better.</returns>
    public static bool IsUpgradeFor(BotPlayer bot, Item item) => FindSlot(bot, item) is not null;

    /// <summary>Lets a bot put on whatever is better in its bag. Nothing happens in events.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public static ValueTask TryEquipUpgradesAsync(BotPlayer bot) => bot.RunPersistenceExclusiveAsync(async () =>
    {
        if (bot is not { IsAlive: true, CurrentMiniGame: null, Inventory: { } inventory })
        {
            return;
        }

        foreach (var item in inventory.Items.Where(x => !IsWorn(x)).OrderByDescending(x => GetValue(bot, x)).ToList())
        {
            if (FindSlot(bot, item) is { } slot)
            {
                await PutOnAsync(bot, inventory, item, slot).ConfigureAwait(false);
            }
        }
    });

    /// <summary>Determines whether an item is worn.</summary>
    /// <param name="item">The item of a character.</param>
    /// <returns><c>true</c>, if it isn't in the bag.</returns>
    internal static bool IsWorn(Item item) => item.ItemSlot < StorageLayout.Inventory.SingleSlotCount || item.ItemSlot == EquipmentSlots.PentagramSlot;

    /// <summary>Moves an item of a bot to another place.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <param name="slot">The place.</param>
    /// <returns><c>true</c>, if it's there now.</returns>
    internal static async ValueTask<bool> TryMoveAsync(BotPlayer bot, Item item, byte slot)
    {
        await Move.MoveItemAsync(bot, item.ItemSlot, Storages.Inventory, slot, Storages.Inventory).ConfigureAwait(false);
        return item.ItemSlot == slot;
    }

    /// <summary>Puts on an item from the bag. What is worn there goes into the bag.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="inventory">Its inventory.</param>
    /// <param name="item">The item.</param>
    /// <param name="slot">The place.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask PutOnAsync(BotPlayer bot, IInventoryStorage inventory, Item item, byte slot)
    {
        var worn = inventory.GetItem(slot);
        if (worn is not null && (inventory.CheckInvSpace(worn) is not { } place || !await TryMoveAsync(bot, worn, (byte)place).ConfigureAwait(false)))
        {
            return;
        }

        if (!await TryMoveAsync(bot, item, slot).ConfigureAwait(false) && worn is not null)
        {
            await TryMoveAsync(bot, worn, slot).ConfigureAwait(false);
        }
    }

    private static byte? FindSlot(BotPlayer bot, Item item)
    {
        if (bot is not { Inventory: { } inventory, SelectedCharacter.CharacterClass: { } characterClass }
            || item.Definition is not { IsAmmunition: false } definition
            || !BotFairnessRules.IsGearAllowed(bot, item)
            || !bot.CanWear(item))
        {
            return null;
        }

        if (definition.IsWeapon())
        {
            var groups = BotStarterGear.GetWeaponGroups(BotBuild.Get(bot.Name, characterClass.Number));
            return groups.Contains(definition.Group) ? Choose(BotStarterGear.GetHand(definition)) : null;
        }

        return Choose([.. definition.ItemSlot?.ItemSlots.Where(IsFor).Select(x => (byte)x) ?? []]);

        bool IsFor(int slot) => slot switch
        {
            EquipmentSlots.RightHandSlot => definition.IsShield(),
            >= EquipmentSlots.HelmSlot and <= EquipmentSlots.WingsSlot or EquipmentSlots.PendantSlot => true,
            EquipmentSlots.Ring1Slot or EquipmentSlots.Ring2Slot => !definition.IsTransformationRing(),
            _ => false,
        };

        byte? Choose(params byte[] slots)
        {
            var value = GetValue(bot, item);
            return slots.Where(x => Fits(x) && GetWornValue(x) < value).OrderBy(GetWornValue).Select(x => (byte?)x).FirstOrDefault();
        }

        int GetWornValue(byte slot) => inventory.GetItem(slot) is { } worn ? GetValue(bot, worn) : -1;

        bool Fits(byte slot)
        {
            if (slot > EquipmentSlots.RightHandSlot)
            {
                return true;
            }

            var settings = bot.GameContext.ItemStatSettings;
            var other = inventory.GetItem(slot == EquipmentSlots.LeftHandSlot ? EquipmentSlots.RightHandSlot : EquipmentSlots.LeftHandSlot);
            return inventory.GetItem(slot)?.Definition?.IsAmmunition is not true
                && !HandSlotRules.Conflicts(slot, new ItemFacts(item, settings), other?.Definition is null ? null : new ItemFacts(other, settings));
        }
    }

    private static int GetValue(BotPlayer bot, Item item)
    {
        if (item.Definition is null)
        {
            return 0;
        }

        var facts = new ItemFacts(item, bot.GameContext.ItemStatSettings);
        return facts.DropLevel + (ValuePerLevel * facts.Level) + facts.OptionLevel
            + (facts.HasLuck ? 1 : 0)
            + (facts.IsExcellent ? ExcellentValue : 0)
            + (facts.IsAncient ? AncientValue : 0);
    }
}
