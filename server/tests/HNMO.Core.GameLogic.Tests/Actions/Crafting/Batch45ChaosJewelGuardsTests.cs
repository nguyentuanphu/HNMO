// <copyright file="Batch45ChaosJewelGuardsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #45 guards: Chaos Mix +10..+15 equipment-only matching across realms and Bless/Soul rejection on Dark Raven.</summary>
[TestFixture]
internal sealed class Batch45ChaosJewelGuardsTests : CraftingTestBase
{
    /// <summary>Valid equipment passes +10..+15 Chaos Mix matching across Classic, SeasonSix, and SeasonNine.</summary>
    /// <param name="realm">Target realm.</param>
    /// <param name="fromLevel">Current item level (9..14).</param>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="slot">Equipment slot (0..7).</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.Classic, 9, 0, 1, 0)]
    [TestCase(RealmKind.SeasonSix, 11, 6, 1, 1)]
    [TestCase(RealmKind.SeasonSix, 12, 7, 9, 2)]
    [TestCase(RealmKind.SeasonNine, 14, 12, 3, 7)]
    public async Task PlusTenToFifteenAcceptsEquipmentAcrossRealmsAsync(RealmKind realm, byte fromLevel, byte group, short number, byte slot)
    {
        this.World.Realm = realm;
        var (_, chaos, bless, soul) = this.SetupWildcardUpgradeMix(fromLevel);
        var gear = this.Kind(group, number, slot);
        await this.OpenAsync(1).ConfigureAwait(false);
        this.Money = 10_000_000;

        await this.PutAsync(0, gear, fromLevel).ConfigureAwait(false);
        await this.PutAsync(1, chaos).ConfigureAwait(false);
        await this.PutAsync(2, bless).ConfigureAwait(false);
        await this.PutAsync(3, soul).ConfigureAwait(false);

        var handler = new SimpleItemCraftingHandler(this.Settings);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.Null);
    }

    /// <summary>Non-equipment items (Box of Kundun, rings, seeds, orbs, pendants, Dark Raven) are rejected from +10..+15 Chaos Mix across Classic, SeasonSix, and SeasonNine.</summary>
    /// <param name="realm">Target realm.</param>
    /// <param name="kind">Non-equipment category.</param>
    /// <param name="fromLevel">Current item level (9..14).</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.Classic, "box", 9)]
    [TestCase(RealmKind.SeasonSix, "box", 12)]
    [TestCase(RealmKind.SeasonNine, "box", 14)]
    [TestCase(RealmKind.Classic, "ring", 9)]
    [TestCase(RealmKind.SeasonSix, "ring", 10)]
    [TestCase(RealmKind.SeasonNine, "ring", 13)]
    [TestCase(RealmKind.SeasonSix, "seed", 9)]
    [TestCase(RealmKind.SeasonNine, "seed", 14)]
    [TestCase(RealmKind.Classic, "orb", 9)]
    [TestCase(RealmKind.SeasonSix, "orb", 11)]
    [TestCase(RealmKind.SeasonNine, "orb", 14)]
    [TestCase(RealmKind.SeasonSix, "pendant", 9)]
    [TestCase(RealmKind.SeasonSix, "raven", 9)]
    public async Task PlusTenToFifteenRejectsNonEquipmentAcrossRealmsAsync(RealmKind realm, string kind, byte fromLevel)
    {
        this.World.Realm = realm;
        var (_, chaos, bless, soul) = this.SetupWildcardUpgradeMix(fromLevel);
        var itemDef = kind switch
        {
            "box" => this.Kind(14, 11),
            "ring" => this.Kind(13, 8, InventoryConstants.Ring1Slot),
            "seed" => this.Kind(12, 60),
            "orb" => this.Kind(12, 7),
            "pendant" => this.Kind(13, 12, InventoryConstants.PendantSlot),
            "raven" => this.Kind(13, 5, InventoryConstants.RightHandSlot),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        await this.OpenAsync(1).ConfigureAwait(false);
        this.Money = 10_000_000;
        await this.PutAsync(0, itemDef, fromLevel).ConfigureAwait(false);
        await this.PutAsync(1, chaos).ConfigureAwait(false);
        await this.PutAsync(2, bless).ConfigureAwait(false);
        await this.PutAsync(3, soul).ConfigureAwait(false);

        var handler = new SimpleItemCraftingHandler(this.Settings);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.EqualTo(CraftingResult.LackingMixItems));
    }

    /// <summary>Jewels of Bless and Soul are rejected on a Dark Raven while normal upgradable gear succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BlessAndSoulRejectDarkRavenButAllowNormalEquipmentAsync()
    {
        var ravenDef = this.Kind(13, 5, InventoryConstants.RightHandSlot);
        ravenDef.MaximumItemLevel = 50;
        var swordDef = this.Kind(0, 1, InventoryConstants.LeftHandSlot);
        swordDef.MaximumItemLevel = 15;
        var blessDef = this.Kind(14, 13);
        var soulDef = this.Kind(14, 14);

        await this.Player.DisposeAsync().ConfigureAwait(false);
        this.World.Random = new ScriptedRandomSource(0.0, 0.0);
        (this.Player, this.Views) = await this.EnterAsync().ConfigureAwait(false);

        var raven = await this.AddAsync(12, ravenDef, 255).ConfigureAwait(false);
        raven.Level = 1;
        var sword = await this.AddAsync(20, swordDef, 20).ConfigureAwait(false);
        sword.Level = 0;
        var bless = await this.AddAsync(28, blessDef, 1).ConfigureAwait(false);
        var soul = await this.AddAsync(36, soulDef, 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(raven.IsDarkRaven(), Is.True);
            Assert.That(raven.CanLevelBeUpgraded(), Is.False);
            Assert.That(sword.CanLevelBeUpgraded(), Is.True);
        });

        var blessHandler = new BlessJewelConsumeHandlerPlugIn();
        var soulHandler = new SoulJewelConsumeHandlerPlugIn();

        var blessOnRaven = await blessHandler.ConsumeItemAsync(this.Player, bless, raven, FruitUsage.Undefined).ConfigureAwait(false);
        var soulOnRaven = await soulHandler.ConsumeItemAsync(this.Player, soul, raven, FruitUsage.Undefined).ConfigureAwait(false);
        var blessOnSword = await blessHandler.ConsumeItemAsync(this.Player, bless, sword, FruitUsage.Undefined).ConfigureAwait(false);
        sword.Level = 6;
        var soulOnSword = await soulHandler.ConsumeItemAsync(this.Player, soul, sword, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(blessOnRaven, Is.False);
            Assert.That(soulOnRaven, Is.False);
            Assert.That(raven.Level, Is.EqualTo((byte)1));
            Assert.That(blessOnSword, Is.True);
            Assert.That(soulOnSword, Is.True);
            Assert.That(sword.Level, Is.EqualTo((byte)7));
        });
    }

    private (Model.ItemDefinition Chaos, Model.ItemDefinition Bless, Model.ItemDefinition Soul, Model.ItemDefinition ResultDummy) SetupWildcardUpgradeMix(byte fromLevel)
    {
        var chaos = this.Kind(12, 15);
        var bless = this.Kind(14, 13);
        var soul = this.Kind(14, 14);
        var gearReq = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            MinimumItemLevel = fromLevel,
            MaximumItemLevel = fromLevel,
            Reference = 1,
            SuccessResult = MixResult.StaysAsIs,
            FailResult = MixResult.Disappear,
        };
        this.Settings.RequiredItems.Add(gearReq);
        this.Require(chaos);
        this.Require(bless);
        this.Require(soul);
        this.Give(null, x => (x.Reference, x.AddLevel) = (1, 1));
        this.Settings.SuccessPercent = 50;
        this.Settings.MaximumSuccessPercent = 90;
        this.Settings.ResultItemSelect = ResultItemSelection.All;
        return (chaos, bless, soul, chaos);
    }
}
