// <copyright file="Batch126ItemSerialTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Actions.Crafting;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies Batch 126 item serial guarantees across every item-creation path:
/// Chaos Machine crafting (in the same save), ground drop pickup, NPC shop purchase,
/// gift/mission reward grants, and event/quest rewards.
/// </summary>
[TestFixture]
internal sealed class Batch126ItemSerialTests : ActionTestBase
{
    private const byte MixRecipeNumber = 3;

    /// <summary>
    /// A newly crafted Chaos Machine result item receives a non-empty serial distinct from
    /// the consumed ingredient, and that serial is persisted in the same mix save.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CraftedItemReceivesSerialInSameSaveAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = 2_000_000_000;

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = 100 };
        var recipe = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = MixRecipeNumber,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var inputKind = ModelBuilder.Definition();
        (inputKind.Group, inputKind.Number, inputKind.Width, inputKind.Height, inputKind.Name, inputKind.Value) = (12, 15, 1, 1, "Chaos", 0);
        inputKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(inputKind);

        var resultKind = ModelBuilder.Definition();
        (resultKind.Group, resultKind.Number, resultKind.Width, resultKind.Height, resultKind.Name, resultKind.Value) = (14, 13, 1, 1, "Bless", 0);
        resultKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(resultKind);

        var requiredInput = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
        };
        requiredInput.PossibleItems.Add(inputKind);
        settings.RequiredItems.Add(requiredInput);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = resultKind });

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = "SerialCrafter";
        character.Inventory!.Money = 1_000;

        var ingredient = ModelBuilder.Item(inputKind);
        ingredient.Id = Guid.NewGuid();
        ingredient.Durability = 1;
        ingredient.Serial = Guid.NewGuid();
        ingredient.ItemSlot = Bag;
        var ingredientSerial = ingredient.Serial.Value;
        character.Inventory.Items.Add(ingredient);

        store.SeedCharacter(character);

        var liveCharacter = store.LoadCharacter(character.Id, world.Configuration);
        var (player, _) = await world.EnterAsync(liveCharacter).ConfigureAwait(false);
        await using var playerScope = player.ConfigureAwait(false);
        store.WatchPlayer(player);

        var machine = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238, Designation = "ChaosGoblin" },
            world.FirstMap)
        {
            Position = new Point(101, 100),
        };
        machine.Definition.ItemCraftings.Add(recipe);

        await new TalkNpcAction().TalkToNpcAsync(player, machine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        await new ItemCraftAction().MixItemsAsync(player, MixRecipeNumber, 0).ConfigureAwait(false);

        var windowResult = player.TemporaryStorage!.Items.Single();
        var persisted = store.LoadCharacter(character.Id, world.Configuration);
        var persistedResult = persisted.Inventory!.Items.Single(i => i.Definition?.Number == resultKind.Number);

        Assert.Multiple(() =>
        {
            Assert.That(store.CompletedSaves, Is.EqualTo(1));
            Assert.That(windowResult.Serial.HasValue && windowResult.Serial.Value != Guid.Empty, Is.True);
            Assert.That(windowResult.Serial, Is.Not.EqualTo(ingredientSerial));
            Assert.That(persistedResult.Serial, Is.EqualTo(windowResult.Serial));
        });
    }

    /// <summary>
    /// Picking up a dropped item whose template has no serial assigns a non-empty serial
    /// to the stored item placed in player inventory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DropPickupItemReceivesSerialAsync()
    {
        var kind = this.Kind();
        kind.IsDroppable = true;

        var droppedValues = new TemporaryItem { Definition = kind, Durability = 1 };
        var drop = new DroppedItem(droppedValues, new Point(101, 100), this.World.FirstMap, TimeSpan.FromMinutes(1));
        await this.World.FirstMap.AddAsync(drop).ConfigureAwait(false);

        await new PickupItemAction().PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);

        var pickedUp = this.Player.Inventory!.GetItem(Bag);
        Assert.Multiple(() =>
        {
            Assert.That(pickedUp, Is.Not.Null);
            Assert.That(pickedUp!.Serial.HasValue && pickedUp.Serial.Value != Guid.Empty, Is.True);
        });
    }

    /// <summary>
    /// Buying an item from an NPC merchant whose offer has no serial assigns a non-empty
    /// serial to the purchased item placed in player inventory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NpcShopPurchasedItemReceivesSerialAsync()
    {
        this.Money = 10_000;
        var def = this.Kind();
        def.Value = 1_000;

        var offer = ModelBuilder.Item(def);
        offer.ItemSlot = 5;
        offer.Durability = 1;
        offer.Serial = null;

        var npc = this.Npc(NpcWindow.Merchant);
        npc.Definition.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        npc.Definition.MerchantStore.Items.Add(offer);

        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        await new BuyNpcItemAction().BuyItemAsync(this.Player, 5).ConfigureAwait(false);

        var bought = this.Player.Inventory!.GetItem(Bag);
        Assert.Multiple(() =>
        {
            Assert.That(bought, Is.Not.Null);
            Assert.That(bought!.Serial.HasValue && bought.Serial.Value != Guid.Empty, Is.True);
        });
    }

    /// <summary>
    /// Granting a gift/mission reward item via <see cref="Player.CreateStoredItem"/> (the shared path
    /// used by <c>HnmoRewardHelper</c>) assigns a non-empty serial to the stored item placed in inventory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftRewardItemReceivesSerialAsync()
    {
        var blessDef = this.Kind();
        blessDef.Group = 14;
        blessDef.Number = 13;
        blessDef.Name = "Jewel of Bless";
        blessDef.Durability = 1;
        blessDef.IsActive = true;
        this.World.Configuration.Items.Add(blessDef);

        var createStored = typeof(Player).GetMethod("CreateStoredItem", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var granted = (Model.Item)createStored.Invoke(this.Player, [new TemporaryItem { Definition = blessDef, Durability = 1 }])!;
        Assert.That(await this.Player.Inventory!.AddItemAsync(Bag, granted).ConfigureAwait(false), Is.True);

        var inBag = this.Player.Inventory.GetItem(Bag);
        Assert.Multiple(() =>
        {
            Assert.That(inBag, Is.Not.Null);
            Assert.That(inBag!.Serial.HasValue && inBag.Serial.Value != Guid.Empty, Is.True);
        });
    }

    /// <summary>
    /// Granting a quest/event reward item whose template has no serial via <see cref="Player.CreateStoredItem"/>
    /// (the shared path used by <c>QuestRewards</c> and <c>MiniGameRewards</c>) assigns a non-empty serial.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventRewardItemReceivesSerialAsync()
    {
        var rewardDef = this.Kind();
        rewardDef.Durability = 1;
        rewardDef.IsActive = true;

        var template = ModelBuilder.Item(rewardDef);
        template.Durability = 1;
        template.Serial = null;

        var createStored = typeof(Player).GetMethod("CreateStoredItem", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var rewarded = (Model.Item)createStored.Invoke(this.Player, [template])!;
        Assert.That(await this.Player.Inventory!.AddItemAsync(Bag, rewarded).ConfigureAwait(false), Is.True);

        var inBag = this.Player.Inventory.GetItem(Bag);
        Assert.Multiple(() =>
        {
            Assert.That(inBag, Is.Not.Null);
            Assert.That(inBag!.Serial.HasValue && inBag.Serial.Value != Guid.Empty, Is.True);
        });
    }
}
