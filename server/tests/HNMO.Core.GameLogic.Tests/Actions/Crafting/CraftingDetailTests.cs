// <copyright file="CraftingDetailTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what combining items leaves behind, and for the rarer kinds of recipes.</summary>
[TestFixture]
internal sealed class CraftingDetailTests : CraftingTestBase
{
    /// <summary>What is made of a bound item is bound too, and the used up one is deleted.</summary>
    /// <param name="isBound">Whether the used item is bound.</param>
    [Test]
    public async Task BoundAndDeletedAsync([Values] bool isBound)
    {
        var provider = await this.ReopenAsync().ConfigureAwait(false);
        var (jewel, sword) = (this.Kind(12, 15), this.Kind(0, 1, 0));
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        this.Require(jewel);
        this.Give(sword);
        var used = await this.PutAsync(0, jewel).ConfigureAwait(false);
        if (isBound)
        {
            this.Restrictions.Bound.Add(used);
        }

        provider.Log.Clear();
        await this.MixAsync().ConfigureAwait(false);
        Assert.That(this.Restrictions.IsBound(this.Left.Single()), Is.EqualTo(isBound));
        Assert.That(provider.Log, Has.One.EqualTo("DeleteAsync"));
    }

    /// <summary>An item protects others only if the combination fails.</summary>
    /// <param name="isSuccess">Whether it succeeds.</param>
    [Test]
    public async Task ProtectedAsync([Values] bool isSuccess)
    {
        var (talisman, sword) = (this.Kind(13, 1), this.Kind(0, 1, 0));
        this.Settings.SuccessPercent = isSuccess ? (byte)100 : (byte)0;
        this.Require(talisman, x => (x.Reference, x.FailResult) = (1, MixResult.DisappearAndProtectReferencedItems));
        this.Require(sword, x => x.Reference = 1);
        await this.PutAsync(0, talisman).ConfigureAwait(false);
        await this.PutAsync(1, sword).ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        Assert.That(this.Left.Select(x => x.Definition), Is.EqualTo(isSuccess ? [] : new ItemDefinition[] { sword }));
    }

    /// <summary>A failed Chaos Weapon downgrade preserves luck and rolls level in 0..Level-1.</summary>
    [Test]
    public async Task LostLuckAsync()
    {
        var provider = await this.ReopenAsync(1, 1, 1).ConfigureAwait(false);
        this.Settings.SuccessPercent = 0;
        var sword = this.Kind(0, 1, 0);
        this.Require(sword, x => (x.MaximumItemLevel, x.FailResult) = (15, MixResult.ChaosWeaponAndFirstWingsDowngradedRandom));
        var item = await this.PutAsync(0, sword, 6, 20, (ModelBuilder.Option(ItemOptionTypes.Luck), 0)).ConfigureAwait(false);
        provider.Log.Clear();
        await this.MixAsync().ConfigureAwait(false);
        Assert.That((item.ItemOptions.Count, provider.Log.Count(x => x == "DeleteAsync"), item.Level), Is.EqualTo((1, 0, (byte)1)));
    }

    /// <summary>A maximum of 0 is no limit.</summary>
    [Test]
    public async Task NoMaximumAsync()
    {
        var jewel = this.Kind(12, 15);
        this.Require(jewel, x => (x.MinimumAmount, x.MaximumAmount) = (1, 0));
        await this.PutAsync(0, jewel, durability: 7).ConfigureAwait(false);
        await this.PutAsync(1, jewel, durability: 8).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Does.Contain("mix Success"));
        Assert.That(this.Left, Is.Empty);
    }

    /// <summary>Items which disappear leave their place to the new one, also if they protect others.</summary>
    /// <param name="result">What happens to the item, which fills the window.</param>
    /// <param name="answer">The answer.</param>
    [TestCase(MixResult.Disappear, "mix Success 0 +0")]
    [TestCase(MixResult.DisappearAndProtectReferencedItems, "mix Success 0 +0")]
    [TestCase(MixResult.StaysAsIs, "mix TooManyItems")]
    public async Task PlaceAsync(MixResult result, string answer)
    {
        var (big, sword) = (this.Kind(1, 1), this.Kind(0, 1, 0));
        (big.Width, big.Height) = (8, 4);
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        this.Require(big, x => x.SuccessResult = result);
        this.Give(sword);
        await this.PutAsync(0, big).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Does.Contain(answer));
    }

    /// <summary>If one of several items is drawn, there must be a place for each.</summary>
    /// <param name="height">The height of the bigger one.</param>
    /// <param name="answer">The answer.</param>
    [TestCase(3, "mix Success 8 +0")]
    [TestCase(4, "mix TooManyItems")]
    public async Task PlaceForEachAsync(byte height, string answer)
    {
        await this.OpenAsync(0).ConfigureAwait(false);
        var (stays, small, big) = (this.Kind(1, 1), this.Kind(0, 1, 0), this.Kind(0, 2, 0));
        (stays.Width, stays.Height) = (8, 1);
        big.Height = height;
        this.Require(stays, x => x.SuccessResult = MixResult.StaysAsIs);
        this.Give(small);
        this.Give(big);
        await this.PutAsync(0, stays).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Does.Contain(answer));
    }

    /// <summary>Whoever leaves with the window open keeps what was made, but doesn't get back what was used up.</summary>
    [Test]
    public async Task LeavesAsync()
    {
        var (jewel, sword) = (this.Kind(12, 15), this.Kind(0, 1, 0));
        await new PlayerActions.CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await this.AddAsync(20, jewel).ConfigureAwait(false);
        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(this.Recipe);
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        this.Require(jewel);
        this.Give(sword);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Does.Contain("mix Success 0 +0"));
        var stored = this.Player.SelectedCharacter!.Inventory!;
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(stored.Items.Single().Definition, Is.EqualTo(sword));
    }

    /// <summary>Only the item which the result names gets a level, and no more than its kind can have.</summary>
    /// <param name="level">The level before.</param>
    /// <param name="after">The level after.</param>
    [TestCase(9, 11)]
    [TestCase(14, 15)]
    [TestCase(15, 15)]
    public async Task LevelAsync(byte level, byte after)
    {
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        var (sword, shield) = (this.Kind(0, 1, 0), this.Kind(6, 1, 1));
        this.Require(sword, x => (x.Reference, x.MaximumItemLevel, x.SuccessResult) = (1, 15, MixResult.StaysAsIs));
        this.Require(shield, x => (x.Reference, x.MaximumItemLevel, x.SuccessResult) = (2, 15, MixResult.StaysAsIs));
        this.Give(null, x => (x.Reference, x.AddLevel) = (1, 2));
        await this.PutAsync(0, sword, level).ConfigureAwait(false);
        await this.PutAsync(1, shield, level).ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        Assert.That(this.Left.Select(x => x.Level), Is.EqualTo(new[] { after, level }));
    }

    /// <summary>The dead can't combine anything.</summary>
    [Test]
    public async Task DeadAsync()
    {
        await this.OpenAsync(2).ConfigureAwait(false);
        var jewel = this.Kind(12, 15);
        this.Require(jewel);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        var window = this.Window;
        await this.KillAsync().ConfigureAwait(false);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.Empty);

        // The death also closes the window, which brings the item back.
        Assert.That(() => window.Items.Concat(this.Player.Inventory!.Items).Count(), Is.EqualTo(1).After(2000, 5));
    }

    /// <summary>A weapon which has no skill gets none, and no draw is made for it.</summary>
    [Test]
    public async Task NoSkillAsync()
    {
        this.Use<ChaosWeaponAndFirstWingsCrafting>();
        await this.OpenAsync(0).ConfigureAwait(false);
        var (jewel, axe) = (this.Kind(12, 15), this.Kind(2, 6, 0));
        this.Require(jewel);
        this.Give(axe);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        Assert.That((this.Left.Single().HasSkill, this.Random.Draws.Count), Is.EqualTo((false, 1)));
    }

    /// <summary>If third wings know only one more option, they get it for both draws.</summary>
    [Test]
    public async Task SingleOptionAsync()
    {
        this.Use<ThirdWingsCrafting>();
        await this.OpenAsync(0, 2, 6, 0, 30, 0, 5).ConfigureAwait(false);
        var (jewel, wings) = (this.Kind(12, 15), this.Kind(12, 36, 7));
        var options = new[] { ModelBuilder.Option(ItemOptionTypes.Option, Stats.HealthRecoveryMultiplier, 0.01f), ModelBuilder.Option(ItemOptionTypes.Option, Stats.PhysicalBaseDmg, 4) };
        wings.PossibleItemOptions.Add(ModelBuilder.Options(options));
        this.Require(jewel);
        this.Give(wings);
        await this.PutAsync(0, jewel).ConfigureAwait(false);
        await this.MixAsync().ConfigureAwait(false);
        Assert.That(this.Left.Single().ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(new[] { ((ItemOption?)options[1], 2) }));
    }

    /// <summary>Opens the window for a player whose data is watched.</summary>
    private async Task<FailingProvider> ReopenAsync(params double[] script)
    {
        this.World.Random = new ScriptedRandomSource(script);
        var result = await this.ReplacePlayerAsync().ConfigureAwait(false);
        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(this.Recipe);
        return result;
    }
}
