// <copyright file="CashShopTimedEffectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for time-limited cash-shop items, timed boosts, login restore, consume guards, and rollback atomicity.</summary>
[TestFixture]
internal sealed class CashShopTimedEffectTests : CashShopTestBase
{
    /// <summary>Verifies timed inventory items set <c>ExpiresAtUtc</c>, permanent items stay <c>null</c>, and period packet timestamps clamp to <c>[1, int.MaxValue]</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimedInventoryItemSetsExpiryAndSendsClampedPeriodPacketAsync()
    {
        var timed = Product(10, this.Thing());
        timed.Duration = TimeSpan.FromHours(2);
        var expectedExpiry = this.World.Clock.UtcNow + timed.Duration;
        var expectedUnix = (uint)new DateTimeOffset(expectedExpiry).ToUnixTimeSeconds();

        var log = await this.BuyAndUseAsync(timed).ConfigureAwait(false);
        var slot = this.Player.Inventory!.Items.Single().ItemSlot;
        Assert.Multiple(() =>
        {
            Assert.That(log[^1], Is.EqualTo("use Success"));
            Assert.That(this.Player.Inventory.Items.Single().ExpiresAtUtc, Is.EqualTo(expectedExpiry));
            Assert.That(log, Has.Member($"period {slot} {expectedUnix}"));
        });

        // Far-future duration clamps to int.MaxValue (no overflow/wrap).
        var clamped = Product(11, this.Thing(number: 2));
        clamped.Duration = TimeSpan.FromDays(365 * 200);
        this.Package(2, clamped);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);
        var clampedLog = this.Views.TakeLog();
        var clampedSlot = this.Player.Inventory.Items.Single(x => x.Definition!.Number == 2).ItemSlot;
        Assert.That(clampedLog, Has.Member($"period {clampedSlot} {int.MaxValue}"));

        // Permanent product leaves ExpiresAtUtc null and sends no period packet.
        var permanent = Product(12, this.Thing(number: 3));
        permanent.Duration = TimeSpan.Zero;
        this.Package(3, permanent);
        await this.Actions.BuyAsync(this.Player, 3, 12, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 12).ConfigureAwait(false);
        var permLog = this.Views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory.Items.Single(x => x.Definition!.Number == 3).ExpiresAtUtc, Is.Null);
            Assert.That(permLog, Has.None.StartsWith("period "));
        });
    }

    /// <summary>Verifies timed boost delivery multiplies duration by quantity, extends identical IDs, and persists <c>IsPurchased = true</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimedBoostMultipliesDurationAndStacksSameIdAsync()
    {
        var effectDef = this.CreateEffectDefinition(number: 44, subType: 7, stopByDeath: true);
        var kind = this.Thing(14, 70);
        kind.ConsumeEffect = effectDef;

        var first = Product(10, kind, quantity: 3);
        first.Duration = TimeSpan.FromMinutes(30);
        var start = this.World.Clock.UtcNow;

        var log = await this.BuyAndUseAsync(first).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log[^1], Is.EqualTo("use Success"));
            var active = this.Player.MagicEffectList.ActiveEffects.Single(x => x.Id == 44);
            Assert.That(active.IsPurchased, Is.True);
            Assert.That(active.KeepsAcrossLogout, Is.True);
            Assert.That(active.ExpiresAtUtc, Is.EqualTo(start + TimeSpan.FromMinutes(90)));

            var row = this.Player.SelectedCharacter!.TimedEffects.Single(x => x.EffectNumber == 44);
            Assert.That(row.IsPurchased, Is.True);
            Assert.That(row.ExpiresAtUtc, Is.EqualTo(start + TimeSpan.FromMinutes(90)));
        });

        // Purchased boost survives character death even when StopByDeath = true.
        await this.Player.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);
        Assert.That(this.Player.MagicEffectList.HasEffect(44), Is.True);

        // Extending the same effect ID adds remaining time.
        var second = Product(11, kind, quantity: 1);
        second.Duration = TimeSpan.FromMinutes(60);
        this.Package(2, second);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            var active = this.Player.MagicEffectList.ActiveEffects.Single(x => x.Id == 44);
            Assert.That(active.ExpiresAtUtc, Is.EqualTo(start + TimeSpan.FromMinutes(150)));
            Assert.That(this.Player.SelectedCharacter!.TimedEffects.Single(x => x.EffectNumber == 44).ExpiresAtUtc, Is.EqualTo(start + TimeSpan.FromMinutes(150)));
        });
    }

    /// <summary>Verifies a different effect with same <c>SubType</c> is refused when existing is purchased, and replaces when non-purchased.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameSubTypeRefusesOverPurchasedAndReplacesNonPurchasedAsync()
    {
        var existingDef = this.CreateEffectDefinition(number: 50, subType: 9);
        var candidateDef = this.CreateEffectDefinition(number: 51, subType: 9);
        var candidateItem = this.Thing(14, 71);
        candidateItem.ConsumeEffect = candidateDef;

        // Non-purchased active effect gets replaced cleanly.
        var freeEffect = new MagicEffect(existingDef, TimeSpan.FromMinutes(20), []) { KeepsAcrossLogout = true, IsPurchased = false };
        await this.Player.MagicEffectList.AddEffectAsync(freeEffect).ConfigureAwait(false);

        var product = Product(10, candidateItem);
        product.Duration = TimeSpan.FromMinutes(30);
        var log = await this.BuyAndUseAsync(product).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log[^1], Is.EqualTo("use Success"));
            Assert.That(this.Player.MagicEffectList.HasEffect(50), Is.False);
            Assert.That(this.Player.MagicEffectList.HasEffect(51), Is.True);
        });

        // Purchased active effect blocks a different effect with same SubType and keeps product in storage.
        var otherDef = this.CreateEffectDefinition(number: 52, subType: 9);
        var otherItem = this.Thing(14, 72);
        otherItem.ConsumeEffect = otherDef;
        var blocked = Product(11, otherItem);
        blocked.Duration = TimeSpan.FromMinutes(30);
        this.Package(2, blocked);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);

        var blockedLog = this.Views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(blockedLog, Has.Member($"BlueNormal: {PlayerMessage.PurchasedBoostIsActive}"));
            Assert.That(blockedLog[^1], Is.EqualTo("use CannotUse"));
            Assert.That(this.Player.MagicEffectList.HasEffect(51), Is.True);
            Assert.That(this.Player.MagicEffectList.HasEffect(52), Is.False);
        });
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>Verifies <see cref="ApplyMagicEffectConsumeHandlerPlugIn"/> refuses and preserves the item when a purchased boost of same <c>SubType</c> is active.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConsumeHandlerRefusesWhenPurchasedBoostOfSameSubTypeIsActiveAsync()
    {
        var purchasedDef = this.CreateEffectDefinition(number: 60, subType: 12);
        var scrollDef = this.CreateEffectDefinition(number: 61, subType: 12);
        var active = new MagicEffect(purchasedDef, TimeSpan.FromHours(1), []) { IsPurchased = true, KeepsAcrossLogout = true };
        await this.Player.MagicEffectList.AddEffectAsync(active).ConfigureAwait(false);

        var kind = this.Thing(14, 80);
        kind.ConsumeEffect = scrollDef;
        var item = this.Player.PersistenceContext.CreateNew<DataModel.Entities.Item>();
        item.Definition = kind;
        item.Durability = 1;
        await this.Player.Inventory!.AddItemAsync(item).ConfigureAwait(false);

        var handler = new ApplyMagicEffectConsumeHandlerPlugIn();
        this.Views.TakeLog();
        var consumed = await handler.ConsumeItemAsync(this.Player, item, null, default).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(consumed, Is.False);
            Assert.That(this.Player.Inventory.GetItem(item.ItemSlot), Is.SameAs(item));
            Assert.That(this.Player.MagicEffectList.HasEffect(60), Is.True);
            Assert.That(this.Player.MagicEffectList.HasEffect(61), Is.False);
            Assert.That(this.Views.TakeLog(), Has.Member($"BlueNormal: {PlayerMessage.PurchasedBoostIsActive}"));
        });
    }

    /// <summary>Verifies <see cref="CharacterTimedEffectRestore.RestoreOnLoginAsync"/> skips expired rows, normalizes UTC, and orders by purchased desc then expiry asc.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestoreOnLoginOrdersPurchasedFirstAndSkipsExpiredAsync()
    {
        var d1 = this.CreateEffectDefinition(number: 70, subType: 1);
        var d2 = this.CreateEffectDefinition(number: 71, subType: 2);
        var d3 = this.CreateEffectDefinition(number: 72, subType: 3);
        var d4 = this.CreateEffectDefinition(number: 73, subType: 4);

        var nowUtc = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        var character = this.Player.SelectedCharacter!;
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = d1.Number, ExpiresAtUtc = DateTime.SpecifyKind(nowUtc.AddMinutes(-5), DateTimeKind.Unspecified), IsPurchased = true });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = d2.Number, ExpiresAtUtc = DateTime.SpecifyKind(nowUtc.AddMinutes(30), DateTimeKind.Unspecified), IsPurchased = false });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = d3.Number, ExpiresAtUtc = nowUtc.AddMinutes(90), IsPurchased = true });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = d4.Number, ExpiresAtUtc = nowUtc.AddMinutes(45).ToLocalTime(), IsPurchased = true });

        var count = await CharacterTimedEffectRestore.RestoreOnLoginAsync(this.Player, nowUtc).ConfigureAwait(false);
        var restored = this.Player.MagicEffectList.ActiveEffects.Where(x => x.Id is >= 70 and <= 73).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(3));
            Assert.That(this.Player.MagicEffectList.HasEffect(d1.Number), Is.False);
            Assert.That(restored.Single(x => x.Id == d4.Number).IsPurchased, Is.True);
            Assert.That(restored.Single(x => x.Id == d4.Number).ExpiresAtUtc, Is.EqualTo(nowUtc.AddMinutes(45)));
            Assert.That(restored.Single(x => x.Id == d3.Number).IsPurchased, Is.True);
            Assert.That(restored.Single(x => x.Id == d2.Number).IsPurchased, Is.False);
            Assert.That(restored.All(x => x.KeepsAcrossLogout), Is.True);
        });
    }

    /// <summary>Verifies <see cref="CharacterTimedEffectRestore.RestoreOnLoginAsync"/> skips lower-priority rows sharing a <c>SubType</c> already restored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestoreOnLoginSkipsStaleLowerPriorityRowWithSameSubTypeAsync()
    {
        var purchasedDef = this.CreateEffectDefinition(number: 74, subType: 15);
        var staleDef = this.CreateEffectDefinition(number: 75, subType: 15);

        var nowUtc = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        var character = this.Player.SelectedCharacter!;
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = staleDef.Number, ExpiresAtUtc = nowUtc.AddMinutes(10), IsPurchased = false });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = purchasedDef.Number, ExpiresAtUtc = nowUtc.AddMinutes(60), IsPurchased = true });

        var count = await CharacterTimedEffectRestore.RestoreOnLoginAsync(this.Player, nowUtc).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(1));
            Assert.That(this.Player.MagicEffectList.HasEffect(purchasedDef.Number), Is.True);
            Assert.That(this.Player.MagicEffectList.HasEffect(staleDef.Number), Is.False);
            var active = this.Player.MagicEffectList.ActiveEffects.Single(x => x.Id == purchasedDef.Number);
            Assert.That(active.IsPurchased, Is.True);
            Assert.That(active.ExpiresAtUtc, Is.EqualTo(nowUtc.AddMinutes(60)));
        });
    }

    /// <summary>Verifies <see cref="Player.EnterWorldAsync"/> restores active <see cref="CharacterTimedEffect"/> rows ordered by purchased desc then expiry asc, skipping expired rows.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnterWorldRestoresTimedEffectsAndSkipsExpiredAsync()
    {
        var expiredDef = this.CreateEffectDefinition(number: 90, subType: 30);
        var freeDef = this.CreateEffectDefinition(number: 91, subType: 31);
        var purchasedLaterDef = this.CreateEffectDefinition(number: 92, subType: 32);
        var purchasedEarlierDef = this.CreateEffectDefinition(number: 93, subType: 33);

        var nowUtc = this.World.Clock.UtcNow;
        var character = this.World.Character();
        character.Name = "TimedLogin";
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = expiredDef.Number, ExpiresAtUtc = nowUtc.AddMinutes(-1), IsPurchased = true });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = freeDef.Number, ExpiresAtUtc = nowUtc.AddMinutes(10), IsPurchased = false });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = purchasedLaterDef.Number, ExpiresAtUtc = nowUtc.AddMinutes(60), IsPurchased = true });
        character.TimedEffects.Add(new Model.CharacterTimedEffect { EffectNumber = purchasedEarlierDef.Number, ExpiresAtUtc = nowUtc.AddMinutes(20), IsPurchased = true });

        var (player, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(player.MagicEffectList.HasEffect(expiredDef.Number), Is.False);
                Assert.That(player.MagicEffectList.HasEffect(purchasedEarlierDef.Number), Is.True);
                Assert.That(player.MagicEffectList.HasEffect(purchasedLaterDef.Number), Is.True);
                Assert.That(player.MagicEffectList.HasEffect(freeDef.Number), Is.True);

                var purchasedEarlier = player.MagicEffectList.ActiveEffects.Single(x => x.Id == purchasedEarlierDef.Number);
                Assert.That(purchasedEarlier.IsPurchased, Is.True);
                Assert.That(purchasedEarlier.KeepsAcrossLogout, Is.True);
                Assert.That(purchasedEarlier.ExpiresAtUtc, Is.EqualTo(nowUtc.AddMinutes(20)));

                var purchasedLater = player.MagicEffectList.ActiveEffects.Single(x => x.Id == purchasedLaterDef.Number);
                Assert.That(purchasedLater.IsPurchased, Is.True);
                Assert.That(purchasedLater.KeepsAcrossLogout, Is.True);
                Assert.That(purchasedLater.ExpiresAtUtc, Is.EqualTo(nowUtc.AddMinutes(60)));

                var free = player.MagicEffectList.ActiveEffects.Single(x => x.Id == freeDef.Number);
                Assert.That(free.IsPurchased, Is.False);
                Assert.That(free.KeepsAcrossLogout, Is.True);
                Assert.That(free.ExpiresAtUtc, Is.EqualTo(nowUtc.AddMinutes(10)));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies persistence failure during timed item or timed boost claim rolls back cleanly with storage item preserved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveFailureRollsBackTimedItemAndTimedBoostWithoutDuplicationAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        FillPurse(this.Player);
        this.BeSafe();

        var timedItem = Product(10, this.Thing(14, 90));
        timedItem.Duration = TimeSpan.FromHours(1);
        this.Package(1, timedItem);

        var effectDef = this.CreateEffectDefinition(number: 80, subType: 20);
        var boostKind = this.Thing(14, 91);
        boostKind.ConsumeEffect = effectDef;
        var timedBoost = Product(11, boostKind);
        timedBoost.Duration = TimeSpan.FromHours(1);
        this.Package(2, timedBoost);

        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();

        provider.IsFailing = true;
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use SaveFailed"));
            Assert.That(this.Player.Inventory!.Items, Is.Empty);
        });
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(2));

        var boostIndex = (await this.StoredAsync().ConfigureAwait(false)).ToList().FindIndex(x => x.PriceSequence == 11);
        await this.Actions.UseStorageItemAsync(this.Player, boostIndex, 11).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use SaveFailed"));
            Assert.That(this.Player.MagicEffectList.HasEffect(80), Is.False);
            Assert.That(this.Player.SelectedCharacter!.TimedEffects, Is.Empty);
        });
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(2));
        provider.IsFailing = false;
        this.World.Logger.Errors.Clear();
    }

    private Model.MagicEffectDefinition CreateEffectDefinition(short number, byte subType, bool stopByDeath = false)
    {
        var def = new Model.MagicEffectDefinition
        {
            Id = Guid.NewGuid(),
            Number = number,
            SubType = subType,
            StopByDeath = stopByDeath,
            Name = $"Effect {number}",
        };
        var boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        boost.ConstantValue.Value = 5f;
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
