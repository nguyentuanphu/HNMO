// <copyright file="OptionCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the options of the jewels of guardian and harmony, and for refine stones.</summary>
[TestFixture]
internal sealed class OptionCraftingTests : CraftingTestBase
{
    private static readonly Model.IncreasableItemOption Option = ModelBuilder.Option(ItemOptionTypes.Option);
    private static readonly Model.IncreasableItemOption Harmony = ModelBuilder.Option(ItemOptionTypes.HarmonyOption);
    private static readonly Model.IncreasableItemOption[] Guardian = [ModelBuilder.Option(ItemOptionTypes.GuardianOption), ModelBuilder.Option(ItemOptionTypes.GuardianOption)];

    /// <summary>An item for level 380 gets all options against players. It needs +4 and an option, and gets them only once.</summary>
    /// <param name="level">The level.</param>
    /// <param name="optionLevel">The level of the option.</param>
    /// <param name="hasGuardian">Whether it already has such an option.</param>
    /// <param name="isFor380">Whether it can have one.</param>
    /// <param name="isPossible">Whether it works.</param>
    [TestCase(4, 1, false, true, true)]
    [TestCase(3, 1, false, true, false)]
    [TestCase(4, 0, false, true, false)]
    [TestCase(4, 1, true, true, false)]
    [TestCase(4, 1, false, false, false)]
    public async Task GuardianOptionAsync(byte level, int optionLevel, bool hasGuardian, bool isFor380, bool isPossible)
    {
        this.Use<GuardianOptionCrafting>();
        var (gear, jewel) = (this.Kind(7, 9, 2), this.Kind(14, 31));
        this.Require(null, x => (x.Reference, x.MaximumItemLevel, x.SuccessResult, x.FailResult) = (GuardianOptionCrafting.ItemReference, 15, MixResult.StaysAsIs, MixResult.StaysAsIs));
        this.Require(jewel);
        if (isFor380)
        {
            gear.PossibleItemOptions.Add(ModelBuilder.Options(Guardian));
        }

        var item = await this.PutAsync(0, gear, level, 20, hasGuardian ? [(Option, optionLevel), (Guardian[0], 0)] : [(Option, optionLevel)]).ConfigureAwait(false);
        await this.PutAsync(1, jewel).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(isPossible ? ["money 500", $"mix Success 0 +{level}", "money 500"] : new[] { "mix LackingMixItems" }));
        if (isPossible)
        {
            Assert.That(item.ItemOptions.Select(x => x.ItemOption), Is.EqualTo(new[] { Option, Guardian[0], Guardian[1] }));
            Assert.That(this.Left, Is.EqualTo(new[] { item }));
        }
    }

    /// <summary>GuardianOptionCrafting refuses more than 1 level-380 target item with TooManyItems even when MaximumAmount is 0.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuardianOptionRefusesMultipleTargetItemsAsync()
    {
        this.Use<GuardianOptionCrafting>();
        var (gear, jewel) = (this.Kind(7, 9, 2), this.Kind(14, 31));
        gear.PossibleItemOptions.Add(ModelBuilder.Options(Guardian));
        this.Require(null, x => (x.Reference, x.MinimumAmount, x.MaximumAmount, x.MaximumItemLevel, x.SuccessResult, x.FailResult) = (GuardianOptionCrafting.ItemReference, 1, 0, 15, MixResult.StaysAsIs, MixResult.StaysAsIs));
        this.Require(jewel);
        this.Settings.SuccessPercent = 50;

        await this.PutAsync(0, gear, 4, 20, (Option, 1)).ConfigureAwait(false);
        await this.PutAsync(1, gear, 4, 20, (Option, 1)).ConfigureAwait(false);
        await this.PutAsync(2, jewel).ConfigureAwait(false);

        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "mix TooManyItems" }));
    }

    /// <summary>CRAFT-RESTORE-HARMONY-001 and BUG-ACTIONS-13: the level of the option decides the price, and too high ones cost as much as the last.</summary>
    /// <param name="level">The level of the option.</param>
    /// <param name="price">The price.</param>
    [TestCase(5, 150_000)]
    [TestCase(0, 100_000)]
    [TestCase(13, 500_000)]
    [TestCase(14, 500_000)]
    [TestCase(200, 500_000)]
    [TestCase(-1, 100_000)]
    public async Task RestoreHarmonyAsync(int level, int price)
    {
        this.Use<RestoreItemCrafting>();
        this.Require(null, x => (x.MaximumItemLevel, x.SuccessResult) = (15, MixResult.StaysAsIs));
        this.Money = 600_000;
        var item = await this.PutAsync(0, this.Kind(7, 9, 2), 9, 20, (Option, 1), (Harmony, level)).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { $"money {600_000 - price}", "mix Success 0 +9", $"money {600_000 - price}" }));
        Assert.That((this.Left.Single(), item.ItemOptions.Single().ItemOption, item.Durability, this.Random.Draws.Count), Is.EqualTo((item, (ItemOption)Option, 20.0, 0)));
    }

    /// <summary>Without an option there is nothing to take off.</summary>
    [Test]
    public async Task NothingToRestoreAsync()
    {
        this.Use<RestoreItemCrafting>();
        this.Require(null, x => (x.MaximumItemLevel, x.SuccessResult) = (15, MixResult.StaysAsIs));
        await this.PutAsync(0, this.Kind(7, 9, 2), 9, 20, (Option, 1)).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "mix IncorrectMixItems" }));
    }

    /// <summary>Every item has its own chance: a half for a higher refine stone, and a fifth for a lower one.</summary>
    [Test]
    public async Task RefineStonesAsync()
    {
        var excellent = await this.PrepareRefineAsync(49, 50, 19, 20).ConfigureAwait(false);
        var (lower, higher) = (this.Known(14, 43), this.Known(14, 44));
        await this.PutAsync(0, this.Kind(7, 9, 2), 1).ConfigureAwait(false);
        await this.PutAsync(1, this.Kind(7, 9, 2), 1, 1, (excellent, 0)).ConfigureAwait(false);
        await this.PutAsync(2, this.Kind(7, 9, 2), 1).ConfigureAwait(false);
        await this.PutAsync(3, this.Kind(7, 9, 2), 1, 1, (excellent, 0)).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Success 0 +0", "store ChaosMachine 2", "money 500" }));
        Assert.That(this.Left.Select(x => (x.Definition, x.Durability)), Is.EqualTo(new[] { ((ItemDefinition)higher, 1.0), (lower, 1.0) }));
        Assert.That(this.Random.Draws, Has.Count.EqualTo(4));
    }

    /// <summary>If nothing comes out, the items are gone all the same.</summary>
    [Test]
    public async Task NoRefineStoneAsync()
    {
        await this.PrepareRefineAsync(21).ConfigureAwait(false);
        this.Known(14, 43);
        this.Known(14, 44);
        await this.PutAsync(0, this.Kind(7, 9, 2), 1).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 500", "mix Success", "money 500" }));
        Assert.That(this.Left, Is.Empty);
    }

    /// <summary>Which items can't become refine stones.</summary>
    /// <param name="reason">Why not.</param>
    [TestCase("not wearable")]
    [TestCase("ancient")]
    [TestCase("harmony")]
    [TestCase("unknown stones")]
    public async Task CannotRefineAsync(string reason)
    {
        await this.PrepareRefineAsync().ConfigureAwait(false);
        this.Known(14, 43);
        if (reason != "unknown stones")
        {
            this.Known(14, 44);
        }

        var kind = reason == "not wearable" ? this.Kind(14, 1) : this.Kind(7, 9, 2);
        var item = await this.PutAsync(0, kind, 1, 1, reason == "harmony" ? [(Harmony, 0)] : []).ConfigureAwait(false);
        if (reason == "ancient")
        {
            item.ItemSetGroups.Add(ModelBuilder.Set([kind], ModelBuilder.Option(ItemOptionTypes.AncientOption)).Items.Single());
        }

        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "mix IncorrectMixItems" }));
        Assert.That(this.Left, Is.EqualTo(new[] { item }));
    }

    /// <summary>Every name which the database can hold leads to its class; unknown names return <c>null</c>.</summary>
    [Test]
    public void Names()
    {
        string[] names =
        [
            "Craftings.BloodCastleTicketCrafting", "Craftings.ChaosCardCrafting", "Craftings.ChaosWeaponAndFirstWingsCrafting", "Craftings.DarkHorseCrafting", "Craftings.DevilSquareTicketCrafting",
            "Craftings.DinorantCrafting", "Craftings.FenrirUpgradeCrafting", "Craftings.FenrirUpgradeCraftingGold", "Craftings.GuardianOptionCrafting",
            "Craftings.IllusionTempleTicketCrafting", "Craftings.LordsMixCrafting", "Craftings.LuckyItemRefiningCrafting", "Craftings.LuckyItemTicketExchangeCrafting",
            "Craftings.MountSeedSphereCrafting", "Craftings.RefineStoneCrafting", "Craftings.RemoveSeedSphereCrafting",
            "Craftings.RestoreItemCrafting", "Craftings.SecondWingsCrafting", "Craftings.SeedSphereCrafting", "Craftings.SocketWeaponCrafting", "Craftings.ThirdWingsCrafting", "Items.SimpleItemCraftingHandler",
        ];
        Assert.That(names.Select(x => ItemCraftAction.Create($"HNMO.GameLogic.PlayerActions.{x}", this.Settings)?.GetType().FullName), Is.EqualTo(names.Select(x => $"HNMO.GameLogic.PlayerActions.{x}")));
        Assert.That(ItemCraftAction.Create("HNMO.GameLogic.PlayerActions.Craftings.DinorantCrafting", null), Is.Null);
        Assert.That(ItemCraftAction.Create("HNMO.GameLogic.PlayerActions.Craftings.UnknownCrafting", this.Settings), Is.Null);
    }

    private async Task<Model.IncreasableItemOption> PrepareRefineAsync(params double[] script)
    {
        this.Use<RefineStoneCrafting>();
        var excellent = ModelBuilder.Option(ItemOptionTypes.Excellent);
        this.Require(null, x => (x.Reference, x.MinimumAmount, x.MaximumAmount, x.MaximumItemLevel) = (RefineStoneCrafting.LowerRefineStoneReference, 0, 32, 15));
        this.Require(null, x =>
        {
            (x.Reference, x.MinimumAmount, x.MaximumAmount, x.MaximumItemLevel) = (RefineStoneCrafting.HigherRefineStoneReference, 0, 32, 15);
            x.RequiredItemOptions.Add(new Model.ItemOptionType { Id = ItemOptionTypes.Excellent.Id });
        });
        await this.OpenAsync(script).ConfigureAwait(false);
        return excellent;
    }
}
