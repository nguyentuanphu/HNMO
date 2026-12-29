// <copyright file="Batch23ChaosTalismanTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.PlayerActions.Craftings;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #23 P0 fixes: Talisman of Chaos Assembly protection with Reference=0 and stack consumption caps.</summary>
[TestFixture]
internal sealed class Batch23ChaosTalismanTests : CraftingTestBase
{
    /// <summary>On a failed +13 -> +14 mix with Talisman of Chaos Assembly having Reference=0, the +13 target item (Reference=1) is preserved while the talisman and jewels (Reference=0) are consumed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalismanOfChaosAssemblyReferenceZeroPreservesPositiveRefTargetAsync()
    {
        var (gear, chaos, bless, soul, _) = await this.PrepareUpgradeAsync(13, 14, 40, 8_000_000).ConfigureAwait(false);
        this.Settings.SuccessPercent = 40;
        var assembly = this.Kind(14, 96);
        this.Require(assembly, x => (x.MinimumAmount, x.MaximumAmount, x.Reference, x.FailResult) = (0, 1, 0, MixResult.DisappearAndProtectReferencedItems));

        await this.OpenAsync(90).ConfigureAwait(false);
        this.Money = 9_000_000;
        var target = await this.PutAsync(0, gear, 13, 20).ConfigureAwait(false);
        await this.PutAsync(1, chaos).ConfigureAwait(false);
        await this.PutAsync(2, bless).ConfigureAwait(false);
        await this.PutAsync(3, soul).ConfigureAwait(false);
        await this.PutAsync(4, assembly).ConfigureAwait(false);

        var log = await this.MixAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("mix Failed"));
            Assert.That(log, Does.Contain("store ChaosMachine 1"));
            Assert.That(this.Left, Is.EqualTo(new[] { target }));
            Assert.That(target.Level, Is.EqualTo((byte)13));
            Assert.That(target.Durability, Is.EqualTo(20.0));
        });
    }

    /// <summary>Chaos Weapon / 1st Wings mix with stacks of 200 Chaos and 200 Bless (price-based rate, MaximumAmount=0 / MinimumAmount=0) consumes only enough pieces to reach max rate and leaves leftovers intact.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosWeaponPriceBasedLeavesUnusedChaosAndBlessStacksAsync()
    {
        this.Use<ChaosWeaponAndFirstWingsCrafting>();
        (this.Settings.SuccessPercent, this.Settings.MaximumSuccessPercent, this.Settings.NpcPriceDivisor, this.Settings.MoneyPerFinalSuccessPercentage) = (0, 100, 20_000, 10_000);
        var gear = this.Priced(this.Kind(2, 3, 0), 100_000); // 5%
        var chaos = this.Priced(this.Kind(12, 15), 40_000); // 2% per piece
        var bless = this.Priced(this.Kind(14, 13), 100_000); // 5% per piece
        chaos.Durability = 200;
        bless.Durability = 200;

        this.Require(gear, x => (x.MinimumItemLevel, x.MaximumItemLevel, x.MinimumAmount, x.MaximumAmount) = (4, 15, 1, 1));
        this.Require(chaos, x => (x.MinimumAmount, x.MaximumAmount) = (1, 0));
        this.Require(bless, x => (x.MinimumAmount, x.MaximumAmount) = (0, 0));
        this.Give(this.Kind(2, 6, 0));

        await this.OpenAsync(0, 0, 50, 0, 50, 50).ConfigureAwait(false);
        this.Money = 2_000_000;
        await this.PutAsync(0, gear, 6, 20).ConfigureAwait(false);
        var chaosStack = await this.PutAsync(1, chaos, durability: 200).ConfigureAwait(false);
        var blessStack = await this.PutAsync(2, bless, durability: 200).ConfigureAwait(false);

        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 100% 1000000"));
        var log = await this.MixAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("mix Success 0 +0"));
            Assert.That(log, Does.Contain("store ChaosMachine 3"));
            Assert.That(chaosStack.Durability, Is.EqualTo(155.0)); // optional bless consumes 1 piece, contributing rate so 45 chaos pieces consumed
            Assert.That(blessStack.Durability, Is.EqualTo(199.0)); // optional stack consumes >= 1 piece per placed item
            Assert.That(this.Window.Items, Does.Contain(chaosStack));
            Assert.That(this.Window.Items, Does.Contain(blessStack));
        });
    }

    /// <summary>Chaos Weapon / 1st Wings mix without rate scaling consumes only MinimumAmount from stacks of 200 Chaos and 200 Bless.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosWeaponNoRateScalingConsumesOnlyMinimumFromLargeStacksAsync()
    {
        this.Use<ChaosWeaponAndFirstWingsCrafting>();
        (this.Settings.SuccessPercent, this.Settings.MaximumSuccessPercent, this.Settings.NpcPriceDivisor) = (100, 100, 0);
        var chaos = this.Kind(12, 15);
        var bless = this.Kind(14, 13);
        chaos.Durability = 200;
        bless.Durability = 200;

        this.Require(chaos, x => (x.MinimumAmount, x.MaximumAmount) = (1, 0));
        this.Require(bless, x => (x.MinimumAmount, x.MaximumAmount) = (0, 0));
        this.Give(this.Kind(2, 6, 0));

        await this.OpenAsync(0, 50, 0, 50, 50).ConfigureAwait(false);
        var chaosStack = await this.PutAsync(0, chaos, durability: 200).ConfigureAwait(false);
        var blessStack = await this.PutAsync(1, bless, durability: 200).ConfigureAwait(false);

        var log = await this.MixAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("mix Success 2 +0"));
            Assert.That(chaosStack.Durability, Is.EqualTo(199.0));
            Assert.That(blessStack.Durability, Is.EqualTo(199.0)); // optional stack consumes >= 1 piece per placed item
            Assert.That(this.Window.Items, Does.Contain(chaosStack));
            Assert.That(this.Window.Items, Does.Contain(blessStack));
        });
    }

    /// <summary>Mix with a stack of 15 Talismans of Luck consumes at most 10 (leaving 5 intact) and re-shows the leftover stack.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalismanOfLuckStackConsumesAtMostTenAndLeavesFiveAsync()
    {
        this.Settings.SuccessPercent = 40;
        this.Settings.MaximumSuccessPercent = 100;
        var chaos = this.Kind(12, 15);
        var talisman = this.Kind(14, 53);
        talisman.Durability = 15;
        this.Require(chaos);
        this.Give(this.Kind(0, 1, 0));

        await this.OpenAsync(10, 0).ConfigureAwait(false);
        await this.PutAsync(0, chaos).ConfigureAwait(false);
        var talismanStack = await this.PutAsync(1, talisman, durability: 15).ConfigureAwait(false);

        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 50% 0"));
        var log = await this.MixAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("mix Success 0 +0"));
            Assert.That(log, Does.Contain("store ChaosMachine 2"));
            Assert.That(talismanStack.Durability, Is.EqualTo(5.0));
            Assert.That(this.Window.Items, Does.Contain(talismanStack));
        });
    }

    /// <summary>Mix with 15 Talismans of Luck when base rate is already 95% consumes only 5 to reach 100%.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalismanOfLuckDoesNotWastePastMaxRateAsync()
    {
        this.Settings.SuccessPercent = 95;
        this.Settings.MaximumSuccessPercent = 100;
        var chaos = this.Kind(12, 15);
        var talisman = this.Kind(14, 53);
        talisman.Durability = 15;
        this.Require(chaos);
        this.Give(this.Kind(0, 1, 0));

        await this.OpenAsync(0).ConfigureAwait(false);
        await this.PutAsync(0, chaos).ConfigureAwait(false);
        var talismanStack = await this.PutAsync(1, talisman, durability: 15).ConfigureAwait(false);

        var log = await this.MixAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("mix Success 0 +0"));
            Assert.That(talismanStack.Durability, Is.EqualTo(10.0));
            Assert.That(this.Window.Items, Does.Contain(talismanStack));
        });
    }

    /// <summary>SimpleItemCraftingHandler with AddPercentage and MaximumAmount=0 consumes only pieces needed to reach max rate.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SimpleHandlerAddPercentageStopsAtMaxRateAsync()
    {
        this.Settings.SuccessPercent = 60;
        this.Settings.MaximumSuccessPercent = 100;
        var jewel = this.Kind(12, 15);
        jewel.Durability = 200;
        this.Require(jewel, x => (x.MinimumAmount, x.MaximumAmount, x.AddPercentage) = (1, 0, 5));
        this.Give(this.Kind(0, 1, 0));

        await this.OpenAsync(0).ConfigureAwait(false);
        var stack = await this.PutAsync(0, jewel, durability: 200).ConfigureAwait(false);

        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo("preview 3 100% 0"));
        var log = await this.MixAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain("mix Success 1 +0"));
            Assert.That(stack.Durability, Is.EqualTo(191.0)); // 1 min + 8 extra * 5% = 100%
            Assert.That(this.Window.Items, Does.Contain(stack));
        });
    }

    private Model.ItemDefinition Priced(Model.ItemDefinition kind, int price)
    {
        kind.PriceDefinition = new Model.ItemPriceDefinition { Id = Guid.NewGuid(), CraftingReferencePrice = price };
        return kind;
    }

    private async Task<(Model.ItemDefinition Gear, Model.ItemDefinition Chaos, Model.ItemDefinition Bless, Model.ItemDefinition Soul, Model.ItemDefinition Talisman)> PrepareUpgradeAsync(byte from, byte to, byte maxRate, int money)
    {
        var (gear, chaos, bless, soul, talisman) = (this.Kind(7, 9, 2), this.Kind(12, 15), this.Kind(14, 13), this.Kind(14, 14), this.Kind(14, 53));
        this.Settings.MaximumSuccessPercent = maxRate;
        this.Settings.Money = money;
        this.Require(gear, x => (x.MinimumItemLevel, x.MaximumItemLevel, x.Reference, x.SuccessResult) = (from, from, 1, MixResult.StaysAsIs));
        this.Require(chaos);
        this.Require(bless);
        this.Require(soul);
        this.Give(null, x => (x.Reference, x.AddLevel) = (1, (byte)(to - from)));
        await Task.CompletedTask.ConfigureAwait(false);
        return (gear, chaos, bless, soul, talisman);
    }
}
