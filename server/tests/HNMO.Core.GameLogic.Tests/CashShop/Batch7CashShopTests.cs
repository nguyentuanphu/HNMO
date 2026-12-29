// <copyright file="Batch7CashShopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #7 Cash Shop delivery, immutable snapshots, effect persistence, and validation guards.</summary>
[TestFixture]
internal sealed class Batch7CashShopTests : CashShopTestBase
{
    /// <summary>Goblin Gold Coin (14/120) credits Goblin Points directly with a PackageBonus receipt, even when inventory is full.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GoblinPointsCoinCreditsBalanceWithPackageBonusReceiptAsync()
    {
        var coinDef = this.Thing(14, 120);
        var fillerDef = this.Thing(14, 1);
        for (var i = 0; i < 64; i++)
        {
            var filler = this.Player.PersistenceContext.CreateNew<DataModel.Entities.Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            Assert.That(await this.Player.Inventory!.AddItemAsync(filler).ConfigureAwait(false), Is.True);
        }

        var product = Product(10, coinDef, price: 50, quantity: 250);
        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);

        var log = this.Views.TakeLog();
        var receipts = await this.ReceiptsAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log, Has.Member("use Success"));
            Assert.That(log, Has.Member("coins 950 1000 1250"));
            Assert.That(this.Player.Account!.GoblinPoints, Is.EqualTo(1250));
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Definition == coinDef), Is.False);
            Assert.That(receipts.Any(r => r.Amount == 250 && r.CoinType == CashShopCoinType.GoblinPoints && CashShopBalanceReceipt.Read(r.Reason)?.Action == nameof(CashShopBalanceReason.PackageBonus)), Is.True);
        });

        // 14/120 configured with a duration is refused.
        var timedCoin = Product(11, coinDef, price: 10, quantity: 10);
        timedCoin.Duration = TimeSpan.FromHours(1);
        this.Package(2, timedCoin);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy NotForSale" }));
    }

    /// <summary>Purchased product snapshots deliver original item, level, quantity, and duration even after catalog edits or removal.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PurchasedProductSnapshotSurvivesCatalogEditAndRemovalAsync()
    {
        var originalDef = this.Thing(14, 1);
        var mutatedDef = this.Thing(14, 2);
        var product = Product(10, originalDef, price: 100, quantity: 1);
        product.ItemLevel = 5;
        product.Duration = TimeSpan.FromHours(3);
        var expectedExpiry = this.World.Clock.UtcNow + TimeSpan.FromHours(3);

        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        var stored = (await this.StoredAsync().ConfigureAwait(false)).Single();
        Assert.That(CashShopBoughtProduct.HasSnapshot(stored), Is.True);
        CashShopBoughtProduct.ClearCacheForTests();

        // Mutate and remove catalog entry after purchase.
        product.ItemDefinition = mutatedDef;
        product.ItemLevel = 0;
        product.Quantity = 99;
        product.Duration = TimeSpan.Zero;
        this.Shop.Packages.Clear();

        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);

        var item = this.Player.Inventory!.Items.Single();
        var remaining = await this.StoredAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            Assert.That(item.Definition, Is.SameAs(originalDef));
            Assert.That(item.Level, Is.EqualTo(5));
            Assert.That(item.Durability, Is.EqualTo(1));
            Assert.That(item.ExpiresAtUtc, Is.EqualTo(expectedExpiry));
            Assert.That(remaining, Is.Empty);
        });
    }

    /// <summary>All active KeepsAcrossLogout effects (including non-purchased elixirs/scrolls) persist across logout and restore remaining duration on login.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NonPurchasedKeepsAcrossLogoutEffectsPersistAndRestoreAsync()
    {
        var scrollDef = this.CreateEffectDefinition(number: 110, subType: 40, power: 10f);
        var tempDef = this.CreateEffectDefinition(number: 111, subType: 41, power: 10f);
        var nowUtc = this.World.Clock.UtcNow;

        var scroll = new MagicEffect(scrollDef, TimeSpan.FromMinutes(45), [])
        {
            KeepsAcrossLogout = true,
            IsPurchased = false,
            ExpiresAtUtc = nowUtc + TimeSpan.FromMinutes(45),
        };
        var temp = new MagicEffect(tempDef, TimeSpan.FromMinutes(45), [])
        {
            KeepsAcrossLogout = false,
            IsPurchased = false,
            ExpiresAtUtc = nowUtc + TimeSpan.FromMinutes(45),
        };
        await this.Player.MagicEffectList.AddEffectAsync(scroll).ConfigureAwait(false);
        await this.Player.MagicEffectList.AddEffectAsync(temp).ConfigureAwait(false);

        var savedCount = await CharacterTimedEffectRestore.SaveActiveEffectsAsync(this.Player, nowUtc).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(savedCount, Is.EqualTo(1));
            Assert.That(this.Player.SelectedCharacter!.TimedEffects.Select(r => r.EffectNumber), Is.EqualTo(new[] { (short)110 }));
            Assert.That(this.Player.SelectedCharacter.TimedEffects.Single().IsPurchased, Is.False);
            Assert.That(this.Player.SelectedCharacter.TimedEffects.Single().ExpiresAtUtc, Is.EqualTo(nowUtc + TimeSpan.FromMinutes(45)));
        });

        // Simulate returning 15 minutes later and restoring.
        await this.Player.MagicEffectList.RemoveEffectAsync(110).ConfigureAwait(false);
        var restoredCount = await CharacterTimedEffectRestore.RestoreOnLoginAsync(this.Player, nowUtc + TimeSpan.FromMinutes(15)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(restoredCount, Is.EqualTo(1));
            var restored = this.Player.MagicEffectList.ActiveEffects.Single(x => x.Id == 110);
            Assert.That(restored.IsPurchased, Is.False);
            Assert.That(restored.KeepsAcrossLogout, Is.True);
            Assert.That(restored.Duration, Is.EqualTo(TimeSpan.FromMinutes(30)));
        });
    }

    /// <summary>Price mismatches, displayed-item mismatches, and duplicate package/price IDs are refused without charging coins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PriceMismatchDisplayedItemMismatchAndDuplicateIdsRefusedAsync()
    {
        var sword = this.Thing(14, 1);
        var shield = this.Thing(14, 2);
        this.Package(1, Product(10, sword, price: 200));
        await this.OpenAsync().ConfigureAwait(false);

        // Lower/stale expected price and mismatched displayed item are refused with NotForSale.
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, expectedPrice: 100).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, expectedPrice: 200, expectedItem: new ItemIdentifier(shield.Number, shield.Group)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy NotForSale", "buy NotForSale" }));

        // Duplicate price option IDs are refused with InvalidPriceOption.
        this.Package(2, Product(20, sword, price: 100), Product(20, shield, price: 50));
        await this.Actions.BuyAsync(this.Player, 2, 20, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy InvalidPriceOption" }));

        // Duplicate package IDs are refused with NotForSale.
        this.Package(3, Product(30, sword, price: 100));
        this.Package(3, Product(31, shield, price: 100));
        await this.Actions.BuyAsync(this.Player, 3, 30, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy NotForSale" }));
        Assert.That(this.Player.Account!.WCoinC, Is.EqualTo(1000));
    }

    /// <summary>Boosts with SubType == 0 do not conflict with each other during delivery or login restore.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SubTypeZeroBoostsDoNotConflictOrSuppressEachOtherAsync()
    {
        var defA = this.CreateEffectDefinition(number: 120, subType: 0, power: 5f);
        var defB = this.CreateEffectDefinition(number: 121, subType: 0, power: 8f);
        var itemA = this.Thing(14, 70);
        var itemB = this.Thing(14, 71);
        itemA.ConsumeEffect = defA;
        itemB.ConsumeEffect = defB;

        var prodA = Product(10, itemA);
        prodA.Duration = TimeSpan.FromMinutes(30);
        var prodB = Product(11, itemB);
        prodB.Duration = TimeSpan.FromMinutes(60);

        this.Package(1, prodA, prodB);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.Actions.BuyAsync(this.Player, 1, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.MagicEffectList.HasEffect(120), Is.True);
            Assert.That(this.Player.MagicEffectList.HasEffect(121), Is.True);
        });

        await this.Player.MagicEffectList.RemoveEffectAsync(120).ConfigureAwait(false);
        await this.Player.MagicEffectList.RemoveEffectAsync(121).ConfigureAwait(false);
        var restored = await CharacterTimedEffectRestore.RestoreOnLoginAsync(this.Player, this.World.Clock.UtcNow).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(restored, Is.EqualTo(2));
            Assert.That(this.Player.MagicEffectList.HasEffect(120), Is.True);
            Assert.That(this.Player.MagicEffectList.HasEffect(121), Is.True);
        });
    }

    /// <summary>Permanent products with a duration and zero-power boosts are rejected while keeping the product.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PermanentProductWithDurationAndZeroPowerBoostRefusedAsync()
    {
        var timedVault = Product(10, this.Thing(14, 163));
        timedVault.Duration = TimeSpan.FromDays(7);
        var timedBag = Product(11, this.Thing(14, 162));
        timedBag.Duration = TimeSpan.FromDays(7);
        var timedPotionStack = Product(12, this.Thing(14, 3, stack: 10), quantity: 5);
        timedPotionStack.Duration = TimeSpan.FromHours(1);

        var zeroDef = this.CreateEffectDefinition(number: 130, subType: 55, power: 0f);
        var zeroItem = this.Thing(14, 75);
        zeroItem.ConsumeEffect = zeroDef;
        var zeroBoost = Product(13, zeroItem);
        zeroBoost.Duration = TimeSpan.FromHours(1);

        this.Package(1, timedVault, timedBag, timedPotionStack, zeroBoost);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 12, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 13, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy NotForSale", "buy NotForSale", "buy NotForSale", "buy NotForSale" }));

        var delivery = new TimedEffectProductDelivery(new ItemIdentifier(75, 14));
        Assert.That(delivery.CanDeliver(zeroBoost), Is.False);
        Assert.That(await delivery.DeliverAsync(this.Player, zeroBoost).ConfigureAwait(false), Is.EqualTo(CashShopUseResult.CannotUse));
        Assert.That(this.Player.MagicEffectList.HasEffect(130), Is.False);
    }

    private Model.MagicEffectDefinition CreateEffectDefinition(short number, byte subType, float power)
    {
        var def = new Model.MagicEffectDefinition
        {
            Id = Guid.NewGuid(),
            Number = number,
            SubType = subType,
            Name = $"Effect {number}",
        };
        var boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        boost.ConstantValue.Value = power;
        def.PowerUpDefinitions.Add(new Model.PowerUpDefinition
        {
            Id = Guid.NewGuid(),
            TargetAttribute = Stats.DefenseBase,
            Boost = boost,
        });
        this.World.Configuration.MagicEffects.Add(def);
        return def;
    }
}
