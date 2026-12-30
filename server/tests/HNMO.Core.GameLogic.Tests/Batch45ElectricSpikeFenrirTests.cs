// <copyright file="Batch45ElectricSpikeFenrirTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Tests.Skills;

/// <summary>Regression tests for Batch #45 Electric Spike last-HP preservation.</summary>
[TestFixture]
internal sealed class Batch45ElectricSpikeFenrirTests : SkillUseTestBase
{
    private static readonly AreaSkillAttackAction Action = new();

    /// <summary>Electric Spike never drops an alive party member into the sub-1 HP limbo state.</summary>
    /// <param name="before">Health before Electric Spike.</param>
    /// <param name="expected">Expected health after Electric Spike.</param>
    [TestCase(1000f, 800f)]
    [TestCase(1.25f, 1f)]
    [TestCase(1.2f, 1f)]
    [TestCase(1.0f, 1f)]
    [TestCase(0.5f, 0.5f)]
    [TestCase(0f, 0f)]
    public void ElectricSpikePreservesLastHealthPoint(float before, float expected)
    {
        Assert.That(SkillCosts.GetHealthAfterElectricSpike(before), Is.EqualTo(expected).Within(1e-5f));
    }

    /// <summary>A live party member at 1.0 or 1.2 HP remains alive with 1 HP and still pays 5% mana after a real Electric Spike.</summary>
    /// <param name="startingHealth">The member's health before the spike.</param>
    /// <returns>The task.</returns>
    [TestCase(1.0f)]
    [TestCase(1.2f)]
    public async Task PartyMemberRemainsAliveAfterLowHealthElectricSpikeAsync(float startingHealth)
    {
        var skill = this.Learn(65, SkillType.AreaSkillAutomaticHits, 4, 10);
        skill.AttackDamage = 1;
        this.Add(Stats.SkillMultiplier, 100 - this.Player.Attributes![Stats.SkillMultiplier]);
        var (near, _) = await this.EnterAsync("Member45", 100, 103).ConfigureAwait(false);
        await using var dm = near.ConfigureAwait(false);
        _ = this.World.PartyManager.CreateParty(this.Player, near);
        this.Add(Stats.NearbyPartyMemberCount, 1);
        near.Attributes![Stats.CurrentHealth] = startingHealth;
        this.Player.Attributes![Stats.CurrentHealth] = 500f;
        await this.SpawnAsync(102, 100).ConfigureAwait(false);

        await Action.AttackAsync(this.Player, 0, 65, new(102, 100), 0).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(near.Attributes[Stats.CurrentHealth], Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(near.IsAlive, Is.True);
            Assert.That(near.Attributes[Stats.CurrentMana], Is.EqualTo(95f).Within(1e-5f));
        });
    }
}
