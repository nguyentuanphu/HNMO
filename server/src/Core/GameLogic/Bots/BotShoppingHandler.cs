// <copyright file="BotShoppingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Lets bots sell what they don't need, repair their equipment, and buy potions and ammunition.</summary>
/// <remarks>
/// Unconfirmed: a bot sells items which it could wear or learn from but doesn't want, and jewels above its stock. It never sells potions,
/// its ammunition, tickets or other things. It buys the best potions of which it can pay the whole stock, or else the cheapest ones.
/// It decides that again after each purchase, so that some cheap ones can come before the best ones.
/// </remarks>
public sealed class BotShoppingHandler : IBotErrand
{
    private const byte PotionGroup = 14;
    private const byte AmmunitionGroup = 4;
    private const int FewestPotions = 5;
    private const int PartOfStock = 6;
    private const int FewestAmmunition = 50;
    private const int WantedAmmunition = 255;
    private const int LowestDurabilityPercent = 30;
    private const int FewestFreeSlots = 8;
    private const int MostPurchases = 60;

    private static readonly TalkNpcAction Talk = new();
    private static readonly CloseNpcDialogAction Close = new();
    private static readonly SellItemToNpcAction Sell = new();
    private static readonly ItemRepairAction Repair = new();
    private static readonly BuyNpcItemAction Buy = new();

    /// <inheritdoc />
    public bool IsNeeded(BotPlayer bot)
        => bot.Inventory is { } inventory
            && (GetMissing(bot, inventory).Any()
                || inventory.FreeSlots.Count(x => x >= StorageLayout.Inventory.SingleSlotCount && x != EquipmentSlots.PentagramSlot) < FewestFreeSlots
                || inventory.EquippedItems.Any(x => ItemRepairAction.CanRepair(bot, x)
                    && bot.GameContext.ItemPrices.GetMaximumDurability(x) is > 0 and var maximum
                    && RepairHandler.GetDurabilityPercent(x.Durability, maximum) < LowestDurabilityPercent));

    /// <inheritdoc />
    public int GetUse(BotPlayer bot, MonsterDefinition npc)
        => npc is { MerchantStore: { } store } && NpcWindows.IsStore(npc.NpcWindow) && bot.Inventory is { } inventory
            ? 1 + GetMissing(bot, inventory).Count(supply => store.Items.Any(supply.IsOne))
            : 0;

    /// <inheritdoc />
    public async ValueTask PerformAsync(BotPlayer bot, NonPlayerCharacter npc)
    {
        await Talk.TalkToNpcAsync(bot, npc).ConfigureAwait(false);
        if (bot.OpenedNpc != npc)
        {
            return;
        }

        try
        {
            if (bot.Merchant is { Definition.MerchantStore: { } store } && bot.Inventory is { } inventory)
            {
                await SellJunkAsync(bot, inventory).ConfigureAwait(false);
                await Repair.RepairAllItemsAsync(bot).ConfigureAwait(false);
                foreach (var supply in GetSupplies(bot, inventory))
                {
                    await BuyAsync(bot, inventory, store, supply).ConfigureAwait(false);
                }

                await ReloadAsync(bot, inventory).ConfigureAwait(false);
            }
        }
        finally
        {
            await Close.CloseNpcDialogAsync(bot).ConfigureAwait(false);
        }
    }

    private static List<Supply> GetSupplies(BotPlayer bot, IInventoryStorage inventory)
    {
        var stock = BotFeaturePlugIn.GetConfiguration(bot.GameContext)?.GetEffectivePotionStockCharges() ?? 0;
        var fewest = Math.Max(FewestPotions, stock / PartOfStock);
        List<Supply> result = [new(PotionGroup, 0, 3, fewest, stock), new(PotionGroup, 4, 6, fewest, stock)];
        if (inventory.EquippedItems.FirstOrDefault(x => x.Definition is { Group: AmmunitionGroup, IsAmmunition: false })?.Definition is { } bow)
        {
            var number = BotFairnessRules.GetRequiredAmmunitionNumber(bow);
            result.Add(new(AmmunitionGroup, number, number, FewestAmmunition, WantedAmmunition));
        }

        return result;
    }

    private static IEnumerable<Supply> GetMissing(BotPlayer bot, IInventoryStorage inventory) => GetSupplies(bot, inventory).Where(x => x.Count(inventory) < x.Fewest);

    private static async ValueTask SellJunkAsync(BotPlayer bot, IInventoryStorage inventory)
    {
        var stocks = new Dictionary<ItemDefinition, int>();
        foreach (var item in inventory.Items.Where(x => !BotEquipmentHandler.IsWorn(x)).OrderBy(x => x.ItemSlot).ToList())
        {
            if (IsJunk(bot, item, stocks))
            {
                await Sell.SellItemAsync(bot, item.ItemSlot).ConfigureAwait(false);
            }
        }
    }

    private static bool IsJunk(BotPlayer bot, Item item, Dictionary<ItemDefinition, int> stocks)
    {
        if (item.Definition is not { IsAmmunition: false } definition)
        {
            return false;
        }

        if (definition.ItemSlot is not null)
        {
            return !definition.IsTrainablePet() && !BotEquipmentHandler.IsUpgradeFor(bot, item);
        }

        if (ItemPickupHandler.IsJewel(definition))
        {
            return !HasPlace(BotFeaturePlugIn.GetConfiguration(bot.GameContext)?.GetEffectiveJewelStockPerKind() ?? 0);
        }

        return definition.Skill is not null && !(BotSkillHandler.IsUseful(bot, item) && HasPlace(1));

        bool HasPlace(int stock)
        {
            var before = stocks.GetValueOrDefault(definition);
            stocks[definition] = before + Math.Max(1, (int)item.Durability);
            return before < stock;
        }
    }

    private static async ValueTask BuyAsync(BotPlayer bot, IInventoryStorage inventory, ItemStorage store, Supply supply)
    {
        for (var i = 0; i < MostPurchases && supply.Count(inventory) is var amount && amount < supply.Wanted; i++)
        {
            var offers = store.Items
                .Where(supply.IsOne)
                .Select(x => (Item: x, Price: bot.GameContext.ItemPrices.GetBuyingPrice(x) ?? long.MaxValue, Pieces: Math.Max(1, (int)x.Durability)))
                .Where(x => x.Price <= bot.Money)
                .ToList();
            if (offers.Count == 0)
            {
                return;
            }

            var affordable = offers.FindAll(x => (decimal)x.Price * ((supply.Wanted - amount + x.Pieces - 1) / x.Pieces) <= bot.Money);
            var offer = affordable.Count > 0
                ? affordable.OrderByDescending(x => x.Item.Definition!.Number).ThenByDescending(x => x.Pieces).First()
                : offers.OrderBy(x => (decimal)x.Price / x.Pieces).First();
            var known = inventory.Items.ToHashSet();
            await Buy.BuyItemAsync(bot, offer.Item.ItemSlot).ConfigureAwait(false);
            if (inventory.Items.FirstOrDefault(x => !known.Contains(x)) is not { } bought)
            {
                return;
            }

            if (inventory.Items.FirstOrDefault(x => x != bought && !BotEquipmentHandler.IsWorn(x) && bought.CanPartiallyStackOn(x)) is { } other)
            {
                await BotEquipmentHandler.TryMoveAsync(bot, bought, other.ItemSlot).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Puts new ammunition into the hand if there is none.</summary>
    private static async ValueTask ReloadAsync(BotPlayer bot, IInventoryStorage inventory)
    {
        if (inventory.EquippedItems.FirstOrDefault(x => x.Definition is { Group: AmmunitionGroup, IsAmmunition: false })?.Definition is not { } bow)
        {
            return;
        }

        var slot = BotFairnessRules.GetAmmunitionSlot(bow);
        var number = BotFairnessRules.GetRequiredAmmunitionNumber(bow);
        if (inventory.GetItem(slot) is not { Durability: >= 1 }
            && inventory.Items.FirstOrDefault(x => x is { Definition: { Group: AmmunitionGroup, IsAmmunition: true } definition, Durability: >= 1 } && definition.Number == number) is { } ammunition)
        {
            await BotEquipmentHandler.PutOnAsync(bot, inventory, ammunition, slot).ConfigureAwait(false);
        }
    }

    private sealed record Supply(byte Group, short First, short Last, int Fewest, int Wanted)
    {
        public bool IsOne(Item item) => item.Definition is { } definition && definition.Group == this.Group && definition.Number >= this.First && definition.Number <= this.Last;

        public int Count(IInventoryStorage inventory) => inventory.Items.Where(this.IsOne).Sum(x => (int)x.Durability);
    }
}
