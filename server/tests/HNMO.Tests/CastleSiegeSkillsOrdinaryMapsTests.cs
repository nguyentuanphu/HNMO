// <copyright file="CastleSiegeSkillsOrdinaryMapsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameServer.RemoteView;
using NUnit.Framework;

/// <summary>
/// Verifies N84: the seven Castle Siege skills (44, 45, 46, 57, 73, 74, 269) are blocked outside a running
/// siege by default (taking no mana, AG, or cooldown), allowed when the host turns the switch ON,
/// always blocked on Classic, and advertised via <c>F5 87</c> (1 byte 0/1).
/// </summary>
[TestFixture]
public sealed class CastleSiegeSkillsOrdinaryMapsTests
{
    [TestCase((short)44)]
    [TestCase((short)45)]
    [TestCase((short)46)]
    [TestCase((short)57)]
    [TestCase((short)73)]
    [TestCase((short)74)]
    [TestCase((short)269)]
    public async ValueTask Off_RefusesSiegeSkillOnOrdinaryMap_TakesNoManaAgOrCooldownAsync(short skillNumber)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumMana);
        player.Attributes.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumAbility);
        player.Attributes.TryAddStatAttribute(new StatAttribute(Stats.CurrentAbility, 0));
        player.Attributes[Stats.CurrentMana] = 500;
        player.Attributes[Stats.CurrentAbility] = 500;

        var skill = new TestSkill { Number = skillNumber, Name = $"CS-{skillNumber}" };
        skill.ConsumeRequirements.Add(new AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 50 });
        skill.ConsumeRequirements.Add(new AttributeRequirement { Attribute = Stats.CurrentAbility, MinimumValue = 30 });
        var entry = new SkillEntry { Skill = skill };

        var wasClassic = ClassicRules.ActiveOverride;
        try
        {
            ClassicRules.ActiveOverride = false;
            var consumed = await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(consumed, Is.False);
                Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(500));
                Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(500));
                Assert.That(RealmSkillCooldowns.IsCoolingDown(player, skillNumber, DateTime.UtcNow), Is.False);
            });
        }
        finally
        {
            ClassicRules.ActiveOverride = wasClassic;
        }
    }

    [Test]
    public async ValueTask On_AllowsSiegeSkillOnOrdinaryMap_ClassicStillRefusesAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var rules = new PlayerRulesConfiguration { AllowCastleSiegeSkillsOnOrdinaryMaps = true };
        context.FeaturePlugIns.GetPlugIn<PlayerRulesPlugIn>()!.Configuration = rules;
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumMana);
        player.Attributes.TryAddStatAttribute(new StatAttribute(Stats.CurrentAbility, 0));
        player.Attributes[Stats.CurrentMana] = 500;

        var skill = new TestSkill { Number = 44, Name = "Crescent Moon Slash" };
        skill.ConsumeRequirements.Add(new AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 50 });
        var entry = new SkillEntry { Skill = skill };

        var wasClassic = ClassicRules.ActiveOverride;
        try
        {
            ClassicRules.ActiveOverride = false;
            var allowedOn = await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false);

            ClassicRules.ActiveOverride = true;
            var refusedClassic = await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(allowedOn, Is.True);
                Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(450));
                Assert.That(refusedClassic, Is.False);
                Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(450));
            });
        }
        finally
        {
            ClassicRules.ActiveOverride = wasClassic;
        }
    }

    [Test]
    public async ValueTask Off_SiegeRunningAllows_SiegeOverRefusesAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var rules = new PlayerRulesConfiguration { AllowCastleSiegeSkillsOnOrdinaryMaps = false };
        var skill = new TestSkill { Number = 269, Name = "Charge" };

        var wasClassic = ClassicRules.ActiveOverride;
        try
        {
            ClassicRules.ActiveOverride = false;
            Assert.Multiple(() =>
            {
                Assert.That(rules.IsRefusedCastleSiegeSkill(skill, player, siegeRunningOverride: true), Is.False);
                Assert.That(rules.IsRefusedCastleSiegeSkill(skill, player, siegeRunningOverride: false), Is.True);
            });
        }
        finally
        {
            ClassicRules.ActiveOverride = wasClassic;
        }
    }

    [Test]
    public async ValueTask AreaSkillPath_RefusesSiegeSkillWhenOffAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumMana);
        player.Attributes.TryAddStatAttribute(new StatAttribute(Stats.CurrentAbility, 0));
        player.Attributes[Stats.CurrentMana] = 500;
        var skill = new TestSkill { Number = 74, Name = "Fire Blast" };
        skill.ConsumeRequirements.Add(new AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = 40 });
        var entry = new SkillEntry { Skill = skill };
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);

        var wasClassic = ClassicRules.ActiveOverride;
        try
        {
            ClassicRules.ActiveOverride = false;
            await new AreaSkillAttackAction().AttackAsync(player, 0, 74, new HNMO.Pathfinding.Point(10, 10), 0).ConfigureAwait(false);
            Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(500));
            Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.False);
        }
        finally
        {
            ClassicRules.ActiveOverride = wasClassic;
        }
    }

    [Test]
    public void PacketF587_BuildsExactFiveByteC1Frame()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoCastleSiegeSkillRuleViewPlugIn.BuildFrame(false), Is.EqualTo(new byte[] { 0xC1, 0x05, 0xF5, 0x87, 0x00 }));
            Assert.That(HnmoCastleSiegeSkillRuleViewPlugIn.BuildFrame(true), Is.EqualTo(new byte[] { 0xC1, 0x05, 0xF5, 0x87, 0x01 }));
        });
    }

    [Test]
    public async ValueTask Broadcast_TwoServersOneSave_BothReceiveF587Async()
    {
        var server1 = GameContextTestHelper.CreateGameContext();
        var server2 = GameContextTestHelper.CreateGameContext();
        var p1 = await PlayerTestHelper.CreatePlayerAsync(server1).ConfigureAwait(false);
        var p2 = await PlayerTestHelper.CreatePlayerAsync(server2).ConfigureAwait(false);

        await ((GameContext)server1).AddPlayerAsync(p1).ConfigureAwait(false);
        await ((GameContext)server2).AddPlayerAsync(p2).ConfigureAwait(false);

        await p1.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await p2.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var received = new List<bool>();
        foreach (var player in new[] { p1, p2 })
        {
            Moq.Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IHnmoCastleSiegeSkillRuleViewPlugIn>()!)
                .Setup(r => r.ShowCastleSiegeSkillRuleAsync(Moq.It.IsAny<bool>()))
                .Callback<bool>(received.Add)
                .Returns(ValueTask.CompletedTask);
        }

        var wasClassic = ClassicRules.ActiveOverride;
        try
        {
            ClassicRules.ActiveOverride = false;
            await PlayerRulesPlugIn.BroadcastCastleSiegeSkillRuleAsync([server1, server2], allowed: true).ConfigureAwait(false);
            Assert.That(received, Is.EqualTo(new[] { true, true }));
        }
        finally
        {
            ClassicRules.ActiveOverride = wasClassic;
        }
    }

    private sealed class TestSkill : Skill
    {
        public TestSkill()
        {
            this.Requirements = new List<AttributeRequirement>();
            this.ConsumeRequirements = new List<AttributeRequirement>();
            this.AttributeRelationships = new List<AttributeRelationship>();
        }
    }
}
