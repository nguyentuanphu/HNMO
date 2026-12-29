// <copyright file="Chunk2DropsAndCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Chunk 2A: drops, partial-stack crafting consumption, preview rate tuning, temporary storage returner, and refine-stone weapon validation.</summary>
[TestFixture]
internal sealed class Chunk2DropsAndCraftingTests : ActionTestBase
{
    private static readonly Point DropTarget = new(101, 100);

    /// <summary>Verifies default drop removes 1 piece from a stackable stack, full-stack overload drops all pieces, and <c>ExpiresAtUtc</c> is preserved on detached copies.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DropOnePieceVsFullStackAndPreservesExpiryOnCopyAsync()
    {
        var stackDef = this.Kind();
        (stackDef.Durability, stackDef.IsDroppable) = (10, true);

        var stack = await this.AddAsync(20, stackDef, 5).ConfigureAwait(false);
        await new DropItemAction().DropItemAsync(this.Player, 20, DropTarget).ConfigureAwait(false);

        var drops = this.World.FirstMap.GetObjects().OfType<DroppedItem>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(stack.Durability, Is.EqualTo(4.0));
            Assert.That(drops, Has.Count.EqualTo(1));
            Assert.That(drops[0].Item.Durability, Is.EqualTo(1.0));
            Assert.That(drops[0].Owners, Is.Null);
        });

        await new DropItemAction().DropItemAsync(this.Player, 20, new Point(102, 100), dropFullStack: true).ConfigureAwait(false);
        drops = this.World.FirstMap.GetObjects().OfType<DroppedItem>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.GetItem(20), Is.Null);
            Assert.That(drops, Has.Count.EqualTo(2));
            Assert.That(drops.Select(d => d.Item.Durability), Is.EquivalentTo(new[] { 1.0, 4.0 }));
        });

        // Detached copy preserves ExpiresAtUtc when dropped via an unrestricted test context.
        var expiry = this.World.Clock.UtcNow.AddHours(2);
        var timed = await this.AddAsync(21, stackDef, 1).ConfigureAwait(false);
        timed.ExpiresAtUtc = expiry;
        await new DropItemAction().DropItemAsync(this.Player, 21, new Point(103, 100)).ConfigureAwait(false);
        var timedDrop = this.World.FirstMap.GetObjects().OfType<DroppedItem>().Single(d => d.Position == new Point(103, 100));
        Assert.That(timedDrop.Item.ExpiresAtUtc, Is.EqualTo(expiry));
    }

    /// <summary>Verifies partial-stack crafting consumes only required pieces and keeps bound state on both leftover stack and output item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartialStackCraftingPreservesBoundOnLeftoverAndOutputAsync()
    {
        var jewelDef = this.Kind();
        (jewelDef.Group, jewelDef.Number, jewelDef.Durability) = (14, 13, 10);
        var outDef = this.Kind();
        (outDef.Group, outDef.Number, outDef.Durability) = (0, 1, 50);

        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSelect = ResultItemSelection.All,
        };
        var req = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 5,
            SuccessResult = MixResult.Disappear,
            FailResult = MixResult.Disappear,
        };
        req.PossibleItems.Add(jewelDef);
        settings.RequiredItems.Add(req);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = outDef });

        var crafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 42,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };
        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(crafting);

        var stack = await this.AddAsync(20, jewelDef, 5).ConfigureAwait(false);
        this.Restrictions.Bind(stack);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        var handler = new SimpleItemCraftingHandler(settings);
        var (result, output) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(CraftingResult.Success));
            Assert.That(output, Is.Not.Null);
            Assert.That(stack.Durability, Is.EqualTo(4.0));
            Assert.That(this.Player.TemporaryStorage!.Items, Does.Contain(stack));
            Assert.That(this.Restrictions.IsBound(stack), Is.True);
            Assert.That(this.Restrictions.IsBound(output!), Is.True);
        });
    }

    /// <summary>Verifies <see cref="ItemCraftAction.ShowCraftingPreviewAsync"/> applies <see cref="IRateTuning.GetEffectiveCraftingRate"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CraftingPreviewMatchesEffectiveRateTuningAsync()
    {
        var previous = this.World.RateTuning;
        this.World.RateTuning = new FixedRateTuning(73);
        try
        {
            var jewelDef = this.Kind();
            (jewelDef.Group, jewelDef.Number, jewelDef.Durability) = (12, 15, 1);
            var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 25, MaximumSuccessPercent = 100 };
            var req = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1 };
            req.PossibleItems.Add(jewelDef);
            settings.RequiredItems.Add(req);
            var crafting = new Model.ItemCrafting
            {
                Id = Guid.NewGuid(),
                Number = 7,
                ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
                SimpleCraftingSettings = settings,
            };

            (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(crafting);
            await this.AddAsync(20, jewelDef, 1).ConfigureAwait(false);
            await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

            this.Views.TakeLog();
            await new ItemCraftAction().ShowCraftingPreviewAsync(this.Player).ConfigureAwait(false);

            Assert.That(this.Views.TakeLog(), Has.Member("preview 7 73% 0"));
        }
        finally
        {
            this.World.RateTuning = previous;
        }
    }

    /// <summary>Verifies <see cref="TemporaryStorageReturner"/> returns items to former slot, falls back to any free slot, and queues for next login when full.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TemporaryStorageReturnerPrefersFormerSlotThenFreeSlotThenQueuesForLoginAsync()
    {
        var def = this.Kind();
        var item = await this.AddAsync(30, def, 1).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 30, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        // (a) Former slot 30 is free -> returns to slot 30 on close.
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(this.Player.Inventory!.GetItem(30), Is.SameAs(item));
        });

        // (b) Former slot 30 is occupied -> returns to another free slot.
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 30, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        var blocker = await this.AddAsync(30, def, 1).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.GetItem(30), Is.SameAs(blocker));
            Assert.That(this.Player.Inventory.Items, Does.Contain(item));
            Assert.That(item.ItemSlot, Is.Not.EqualTo((byte)30).And.Not.EqualTo(StorageLayout.NoSlot));
        });

        // (c) Inventory is completely full -> queued with NoSlot and placed on next login once a slot frees up.
        var temp = this.Player.TemporaryStorage!;
        await this.Player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await temp.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
        var filler = this.Kind();
        for (var slot = (byte)StorageLayout.Inventory.FirstSlot; slot < StorageLayout.Inventory.FirstSlot + StorageLayout.Inventory.SlotCount; slot++)
        {
            if (this.Player.Inventory.GetItem(slot) is null)
            {
                await this.AddAsync(slot, filler, 1).ConfigureAwait(false);
            }
        }

        await TemporaryStorageReturner.ReturnAsync(this.Player, temp).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(temp.Items, Is.Empty);
            Assert.That(item.ItemSlot, Is.EqualTo(StorageLayout.NoSlot));
            Assert.That(this.Player.SelectedCharacter!.Inventory!.Items, Does.Contain(item));
        });

        // Free slot 40 and verify login placement puts it back into the bag.
        var freed = this.Player.Inventory.GetItem(40)!;
        await this.Player.Inventory.RemoveItemAsync(freed).ConfigureAwait(false);
        var placed = await TemporaryStorageReturner.PlacePendingItemsOnLoginAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(placed, Is.EqualTo(1));
            Assert.That(this.Player.Inventory.Items, Does.Contain(item));
            Assert.That(item.ItemSlot, Is.Not.EqualTo(StorageLayout.NoSlot));
        });
    }

    /// <summary>Verifies <see cref="RefineStoneCrafting"/> rejects weapons lacking positive minimum weapon damage and accepts valid weapons.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefineStoneCraftingEnforcesMinimumWeaponDamageAsync()
    {
        var lowerStone = this.Kind();
        (lowerStone.Group, lowerStone.Number) = (14, 43);
        var higherStone = this.Kind();
        (higherStone.Group, higherStone.Number) = (14, 44);
        this.World.Configuration.Items.Add(lowerStone);
        this.World.Configuration.Items.Add(higherStone);

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, MaximumSuccessPercent = 100 };
        var req = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            Reference = RefineStoneCrafting.LowerRefineStoneReference,
            MinimumAmount = 1,
            MaximumAmount = 10,
            MaximumItemLevel = 15,
        };
        settings.RequiredItems.Add(req);
        var handler = new RefineStoneCrafting(settings);

        var weaponSlot = new Model.ItemSlotType();
        weaponSlot.ItemSlots.Add(0);
        var weakWeaponDef = this.Kind();
        (weakWeaponDef.Group, weakWeaponDef.Number, weakWeaponDef.ItemSlot) = (0, 1, weaponSlot);

        var validWeaponDef = this.Kind();
        (validWeaponDef.Group, validWeaponDef.Number, validWeaponDef.ItemSlot) = (0, 2, weaponSlot);
        validWeaponDef.BasePowerUpAttributes.Add(new Model.ItemBasePowerUpDefinition
        {
            Id = Guid.NewGuid(),
            TargetAttribute = Stats.MinimumPhysBaseDmgByWeapon,
            BaseValue = 12,
        });

        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        var weak = await this.AddAsync(20, weakWeaponDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.EqualTo(CraftingResult.LackingMixItems));

        await new MoveItemAction().MoveItemAsync(this.Player, 0, Storages.ChaosMachine, 20, Storages.Inventory).ConfigureAwait(false);
        await this.AddAsync(21, validWeaponDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(handler.TryGetRequiredItems(this.Player, out var matched, out _), Is.Null);
        Assert.That(matched.Single().Items.Count(), Is.EqualTo(1));
        Assert.That(weak.Definition, Is.EqualTo(weakWeaponDef));
    }

    private sealed class FixedRateTuning(int craftingRate) : IRateTuning
    {
        public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus) => (defaultSuccess, defaultLuckBonus);

        public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance) => (defaultChance, null);

        public int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate) => craftingRate;

        public int GetEventTicketBonus(Player player) => 0;

        public ValueTask AnnounceCraftingAsync(Player player, Item item) => default;
    }
}
