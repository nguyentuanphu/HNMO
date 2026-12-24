// <copyright file="BotFairnessRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Skills;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what bots leave to the players, what they wear, and whom they attack.</summary>
[TestFixture]
internal sealed class BotFairnessRulesTests : SkillUseTestBase
{
    /// <summary>BOT-CNT-004 of the vectors: without the plug-in there are no limits.</summary>
    [Test]
    public void WithoutSettings()
    {
        this.Player.Account!.IsBot = true;
        foreach (var game in new IGameContext?[] { null, this.World })
        {
            Assert.That(
                (BotFairnessRules.ShouldIncludeBotsInLoadIndicators(game), BotFairnessRules.GetEffectiveMaxWearItemLevel(game), BotFairnessRules.ShouldYieldHuntingSpotsToHumans(game)),
                Is.EqualTo((true, 255, false)));
        }

        Assert.That((BotFairnessRules.IsGearAllowed(this.Player, MakeItem(15, true, true)), BotFairnessRules.ShouldAutoEquipMilestoneWings(this.Player)), Is.EqualTo((true, false)));
    }

    /// <summary>What the settings change.</summary>
    [Test]
    public void WithSettings()
    {
        var settings = this.Use(new());
        Assert.That(
            (BotFairnessRules.ShouldIncludeBotsInLoadIndicators(this.World), BotFairnessRules.GetEffectiveMaxWearItemLevel(this.World), BotFairnessRules.ShouldYieldHuntingSpotsToHumans(this.World)),
            Is.EqualTo((true, 9, true)));
        Assert.That(BotFairnessRules.ShouldAutoEquipMilestoneWings(this.Player), Is.False, "It's a player.");
        this.Player.Account!.IsBot = true;
        Assert.That(BotFairnessRules.ShouldAutoEquipMilestoneWings(this.Player), Is.True);
        (settings.IncludeBotsInLoadIndicators, settings.MaxWearItemLevel, settings.ForbidBossAndGoldenTargets, settings.AutoEquipMilestoneWings) = (false, 20, false, false);
        Assert.That(
            (BotFairnessRules.ShouldIncludeBotsInLoadIndicators(this.World), BotFairnessRules.GetEffectiveMaxWearItemLevel(this.World), BotFairnessRules.ShouldYieldHuntingSpotsToHumans(this.World)),
            Is.EqualTo((false, 15, false)));
        Assert.That(BotFairnessRules.ShouldAutoEquipMilestoneWings(this.Player), Is.False);
    }

    /// <summary>BOT-FAR-001 of the vectors, and more.</summary>
    [TestCase(9, null, false, false, "", true)]
    [TestCase(10, null, false, false, "", false)]
    [TestCase(9, null, true, false, "", true)]
    [TestCase(7, null, false, true, "", false)]
    [TestCase(9, 10, false, false, "", false)]
    [TestCase(10, 9, false, false, "", true)]
    [TestCase(9, null, true, false, "no excellent", false)]
    [TestCase(9, null, false, false, "no excellent", true)]
    [TestCase(9, null, false, true, "ancient", true)]
    [TestCase(15, null, true, true, "player", true)]
    public void Gear(int level, int? targetLevel, bool isExcellent, bool isAncient, string change, bool expected)
    {
        this.Use(new() { AllowExcellentGear = change != "no excellent", AllowAncientGear = change == "ancient" });
        this.Player.Account!.IsBot = change != "player";
        Assert.That(BotFairnessRules.IsGearAllowed(this.Player, MakeItem((byte)level, isExcellent, isAncient), targetLevel), Is.EqualTo(expected));
        Assert.That(BotFairnessRules.IsGearAllowed(this.Player, null), Is.False);
    }

    /// <summary>BOT-FAR-002 of the vectors: bosses and golden monsters are also known by their numbers.</summary>
    [TestCase(2, "Budge Dragon", true)]
    [TestCase(78, "Goblin", false)]
    [TestCase(43, "x", false)]
    [TestCase(53, "x", false)]
    [TestCase(54, "x", false)]
    [TestCase(79, "x", false)]
    [TestCase(80, "x", false)]
    [TestCase(81, "x", false)]
    [TestCase(82, "x", false)]
    [TestCase(83, "x", false)]
    [TestCase(275, "Kundun", false)]
    [TestCase(492, "x", true)]
    [TestCase(493, "x", false)]
    [TestCase(494, "x", false)]
    [TestCase(495, "x", false)]
    [TestCase(496, "x", false)]
    [TestCase(497, "x", false)]
    [TestCase(498, "x", false)]
    [TestCase(499, "x", false)]
    [TestCase(500, "x", false)]
    [TestCase(501, "x", false)]
    [TestCase(502, "x", false)]
    [TestCase(503, "x", true)]
    [TestCase(502, "Golden Napin", false)]
    public void Monsters(int number, string name, bool expected)
    {
        var settings = this.Use(new());
        this.World.BossRules = new Bosses();
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = (short)number, Designation = name };
        Assert.That(BotFairnessRules.IsTargetAllowedForBot(this.Player, definition), Is.True, "It's a player.");
        this.Player.Account!.IsBot = true;
        Assert.That(BotFairnessRules.IsTargetAllowedForBot(this.Player, definition), Is.EqualTo(expected));
        Assert.That(BotFairnessRules.IsTargetAllowedForBot(this.Player, null), Is.True);
        settings.ForbidBossAndGoldenTargets = false;
        Assert.That(BotFairnessRules.IsTargetAllowedForBot(this.Player, definition), Is.True);
    }

    /// <summary>BOT-PVP-001 of the vectors. The cases of a game are with the tests of that game.</summary>
    [TestCase(HeroState.Normal, null, false, false)]
    [TestCase(HeroState.Normal, 2.5, false, false)]
    [TestCase(HeroState.Normal, 3.0, false, false)]
    [TestCase(HeroState.Normal, 3.5, false, true)]
    [TestCase(HeroState.PlayerKillWarning, null, false, false)]
    [TestCase(HeroState.PlayerKiller1stStage, null, false, true)]
    [TestCase(HeroState.PlayerKiller2ndStage, null, false, true)]
    [TestCase(HeroState.Normal, null, true, true)]
    public async Task PlayersAsync(HeroState state, double? remaining, bool isExempted, bool expected)
    {
        var (target, _) = await this.EnterAsync("Target", 101, 100).ConfigureAwait(false);
        target.SelectedCharacter!.State = state;
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerKillPenaltyExemptionPlugIn>(new Exemption { IsExempted = isExempted });
        if (remaining is { } seconds)
        {
            this.World.SelfDefense.OnHit(new(CombatantKind.Player, target), new(CombatantKind.Player, this.Player), new(new(), new()), 1, 0, false, TimeSpan.FromSeconds(seconds));
        }

        Assert.That(BotPvpRules.IsLegalPvpTarget(this.Player, target), Is.EqualTo(expected));
        Assert.That(BotPvpRules.IsLegalPvpTarget(target, this.Player), Is.EqualTo(isExempted), "The other direction doesn't count.");
        Assert.That(BotPvpRules.IsLegalPvpTarget(target, target), Is.False);
    }

    private static Item MakeItem(byte level, bool isExcellent, bool isAncient)
    {
        var definition = ModelBuilder.Definition(3);
        var item = ModelBuilder.Item(definition, level);
        if (isExcellent)
        {
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Excellent) });
        }

        if (isAncient)
        {
            item.ItemSetGroups.Add(ModelBuilder.Set([definition], ModelBuilder.Option(ItemOptionTypes.AncientOption)).Items.Single());
        }

        return item;
    }

    private BotConfiguration Use(BotConfiguration settings)
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = settings });
        return settings;
    }

    private sealed class Bosses : IBossRules
    {
        public bool IsBoss(MonsterDefinition definition, Monster? monster) => definition.Number == 275;
    }

    [Guid("0B0E2A52-5F9A-4E0B-9C07-8F52A2C1D989")]
    private sealed class Exemption : IPlayerKillPenaltyExemptionPlugIn
    {
        public bool IsExempted { get; init; }

        public void CheckExemption(PlayerKillPenaltyExemptionArgs args) => args.IsExempted = this.IsExempted;
    }
}
