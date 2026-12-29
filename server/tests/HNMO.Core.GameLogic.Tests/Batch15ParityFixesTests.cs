// <copyright file="Batch15ParityFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #15: Refine Stone weak-item list, Cash Shop open-view price snapshot guard, and normal-save timed-effect persistence.</summary>
[TestFixture]
internal sealed class Batch15ParityFixesTests : CashShopTestBase
{
    /// <summary>Leather Armor (8,5) and all fixed weak starter items are rejected below +4 for lower refine stones, accepted at +4, while non-weak items remain accepted below +4.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefineStoneUsesFixedWeakItemListBelowPlusFourAsync()
    {
        var lower = this.Thing(14, 43);
        var higher = this.Thing(14, 44);
        Assert.That(lower.Group, Is.EqualTo(14));
        Assert.That(higher.Group, Is.EqualTo(14));

        var armorSlot = new Model.ItemSlotType();
        armorSlot.ItemSlots.Add(3);
        var weaponSlot = new Model.ItemSlotType();
        weaponSlot.ItemSlots.Add(0);

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, MaximumSuccessPercent = 100 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            Reference = RefineStoneCrafting.LowerRefineStoneReference,
            MinimumAmount = 1,
            MaximumAmount = 10,
            MaximumItemLevel = 15,
        });
        var handler = new RefineStoneCrafting(settings);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);

        (byte Group, short Number)[] weakItems =
        [
            (0, 0), (0, 1),
            (1, 0), (1, 1),
            (2, 0), (2, 1),
            (4, 0), (4, 8),
            (5, 0),
            (6, 0), (6, 1), (6, 2),
            (7, 0), (8, 0), (9, 0), (10, 0), (11, 0),
            (7, 2), (8, 2), (9, 2), (10, 2), (11, 2),
            (7, 4), (8, 4), (9, 4), (10, 4), (11, 4),
            (7, 5), (8, 5), (9, 5), (10, 5), (11, 5),
            (7, 6), (8, 6), (9, 6), (10, 6), (11, 6),
            (7, 10), (8, 10), (9, 10), (10, 10), (11, 10),
            (7, 11), (8, 11), (9, 11), (10, 11), (11, 11),
        ];

        // Even with DropLevel = 0 or >= 20, Leather Armor (8, 5) and all weak items below +4 are rejected.
        foreach (var (group, number) in weakItems)
        {
            var def = this.Thing(group, number);
            def.DropLevel = (byte)(group == 8 && number == 5 ? 25 : 0);
            def.ItemSlot = group <= 5 ? weaponSlot : armorSlot;
            if (group <= 5)
            {
                def.BasePowerUpAttributes.Add(new Model.ItemBasePowerUpDefinition
                {
                    Id = Guid.NewGuid(),
                    TargetAttribute = Stats.MinimumPhysBaseDmgByWeapon,
                    BaseValue = 5,
                });
            }

            var item = await this.AddAsync(20, def, 1).ConfigureAwait(false);
            item.Level = 0;
            await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
            Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.EqualTo(CraftingResult.LackingMixItems), $"Expected ({group},{number}) +0 rejected");

            item.Level = 4;
            Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.Null, $"Expected ({group},{number}) +4 accepted");

            await new MoveItemAction().MoveItemAsync(this.Player, 0, Storages.ChaosMachine, 20, Storages.Inventory).ConfigureAwait(false);
            await this.Player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        }

        // Non-weak item (e.g., Plate Armor (8, 9)) stays accepted at +0 even with DropLevel < 20.
        var plateDef = this.Thing(8, 9);
        plateDef.DropLevel = 15;
        plateDef.ItemSlot = armorSlot;
        var plate = await this.AddAsync(20, plateDef, 1).ConfigureAwait(false);
        plate.Level = 0;
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.Null);
    }

    /// <summary>Raising a Cash Shop package price from 100 to 900 while the shop is open refuses the 4-arg BuyAsync with NotForSale and charges no coins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopPriceRaisedWhileOpenRefusesPurchaseWithoutChargingAsync()
    {
        var itemDef = this.Thing(14, 1);
        var product = Product(10, itemDef, price: 100);
        this.Package(1, product);
        FillPurse(this.Player);
        this.BeSafe();

        // Open shop: captures shown price = 100.
        await this.OpenAsync().ConfigureAwait(false);
        this.Views.TakeLog();

        // Raise price in catalog while shop stays open.
        product.Price = 900;
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy NotForSale" }));
            Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(1000));
        });
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);

        // Closing and reopening refreshes the shown price snapshot to 900, so buying succeeds at the new price.
        this.Actions.Close(this.Player);
        await this.OpenAsync().ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog(), Has.Member("buy Success"));
            Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(100));
        });
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>Active KeepsAcrossLogout elixir duration is persisted on normal SaveProgressAsync before logout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ActiveElixirDurationPersistsOnNormalSaveBeforeLogoutAsync()
    {
        var effectDef = new Model.MagicEffectDefinition
        {
            Id = Guid.NewGuid(),
            Number = 123,
            SubType = 55,
            Name = "Test Elixir",
        };
        this.World.Configuration.MagicEffects.Add(effectDef);

        var expiresAt = this.World.Clock.UtcNow + TimeSpan.FromMinutes(42);
        var elixir = new MagicEffect(effectDef, TimeSpan.FromMinutes(42), [])
        {
            KeepsAcrossLogout = true,
            IsPurchased = false,
            ExpiresAtUtc = expiresAt,
        };
        await this.Player.MagicEffectList.AddEffectAsync(elixir).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter!.TimedEffects, Is.Empty);

        var saved = await this.Player.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(saved, Is.True);

        var row = this.Player.SelectedCharacter.TimedEffects.Single(x => x.EffectNumber == 123);
        Assert.Multiple(() =>
        {
            Assert.That(row.ExpiresAtUtc, Is.EqualTo(expiresAt));
            Assert.That(row.IsPurchased, Is.False);
        });
    }
}
