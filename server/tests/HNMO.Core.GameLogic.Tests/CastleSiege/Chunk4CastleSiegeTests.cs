// <copyright file="Chunk4CastleSiegeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for opposing-side siege damage reduction and switched-off reward exclusion.</summary>
[TestFixture]
internal sealed class Chunk4CastleSiegeTests : CastleSiegeBattleTestBase
{
    /// <summary>Verifies active siege opposing-side PvP attacks use the 40% default reduction and 0 disables it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpposingSidePvpAttackApplies40PercentAndZeroDisablesAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (defender, _) = await this.FightAsync("Def", Owner, new(90, 140)).ConfigureAwait(false);
        var (attacker, _) = await this.FightAsync("Att", Wolves, new(90, 141)).ConfigureAwait(false);
        var (ally, _) = await this.FightAsync("Ally", Ally, new(91, 140)).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);

        attacker.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(10_000, AggregateType.AddRaw), Stats.AttackRatePvp);
        attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.AttackDamageIncrease);
        attacker.Attributes.AddElement(new SimpleElement(-attacker.Attributes[Stats.CriticalDamageChance], AggregateType.AddRaw), Stats.CriticalDamageChance);
        attacker.Attributes.AddElement(new SimpleElement(-attacker.Attributes[Stats.ExcellentDamageChance], AggregateType.AddRaw), Stats.ExcellentDamageChance);
        attacker.Attributes.AddElement(new SimpleElement(-attacker.Attributes[Stats.DoubleDamageChance], AggregateType.AddRaw), Stats.DoubleDamageChance);
        attacker.Attributes.AddElement(new SimpleElement(-attacker.Attributes[Stats.DefenseIgnoreChance], AggregateType.AddRaw), Stats.DefenseIgnoreChance);

        defender.Attributes!.AddElement(new SimpleElement(10_000, AggregateType.AddRaw), Stats.MaximumHealth);
        defender.Attributes[Stats.CurrentHealth] = 10_000;
        defender.Attributes.AddElement(new SimpleElement(1f - defender.Attributes[Stats.DamageReceiveDecrement], AggregateType.AddRaw), Stats.DamageReceiveDecrement);
        defender.Attributes.AddElement(new SimpleElement(-defender.Attributes[Stats.DefensePvp], AggregateType.AddRaw), Stats.DefensePvp);
        defender.Attributes.AddElement(new SimpleElement(-defender.Attributes[Stats.DefenseRatePvp], AggregateType.AddRaw), Stats.DefenseRatePvp);
        defender.Attributes.AddElement(new SimpleElement(-defender.Attributes[Stats.MaximumShield], AggregateType.AddRaw), Stats.MaximumShield);
        defender.Attributes[Stats.CurrentShield] = 0;

        Assert.Multiple(() =>
        {
            Assert.That(this.Battle.OpposingSideDamageReductionPercent, Is.EqualTo(40));
            Assert.That(this.Battle.AreOpposingSides(attacker, defender), Is.True);
            Assert.That(this.Battle.AreOpposingSides(ally, defender), Is.False);
        });

        var hitReduced = await attacker.AttackAsync(defender).ConfigureAwait(false);
        defender.Attributes[Stats.CurrentHealth] = 10_000;
        this.Battle.OpposingSideDamageReductionPercent = 0;
        var hitFull = await attacker.AttackAsync(defender).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(hitReduced, Is.Not.Null);
            Assert.That(hitFull, Is.Not.Null);
            Assert.That((int)hitFull!.Value.Hit.TotalDamage, Is.GreaterThan(0));
            Assert.That(
                (int)hitReduced!.Value.Hit.TotalDamage,
                Is.EqualTo(CastleSiegeRules.ApplyOpposingSideDamageReduction((int)hitFull.Value.Hit.TotalDamage, 40)));
        });
    }

    /// <summary>Verifies finishing a siege with a switched-off reward item excludes it and logs a warning.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FinishWithInactiveRewardExcludesItemAndLogsWarningAsync()
    {
        var inactive = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 223,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = false,
        };
        this.World.Configuration.Items.Add(inactive);
        this.Settings.RewardItemDefinition = inactive;
        this.Settings.ParticipantRewardMinSeconds = 1;

        await this.BeginAsync().ConfigureAwait(false);
        await this.FightAsync("Def", Owner, new(90, 140)).ConfigureAwait(false);
        await this.TickAsync(2).ConfigureAwait(false);
        await this.EndAsync().ConfigureAwait(false);

        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration);
        var stored = await context.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Empty);
            Assert.That(
                this.World.Logger.Levels.Zip(this.World.Logger.Messages)
                    .Any(pair => pair.First == LogLevel.Warning && pair.Second.Contains("switched off", StringComparison.OrdinalIgnoreCase)),
                Is.True);
        });
        this.World.Logger.Errors.Clear();
    }
}
