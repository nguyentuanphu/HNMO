// <copyright file="SkillEnergyAndShieldDecreaseUpdatePlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Updates;

/// <summary>Tests for <see cref="SkillEnergyAndShieldDecreaseUpdatePlugIn"/> and the values of a new database.</summary>
[TestFixture]
internal class SkillEnergyAndShieldDecreaseUpdatePlugInTest
{
    /// <summary>A new database has the right values, and the update changes nothing there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewDatabaseHasTheValuesAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        AssertValues(configuration);

        await new SkillEnergyAndShieldDecreaseUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        AssertValues(configuration);
    }

    /// <summary>The update corrects the old values; what a host changed stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateCorrectsOldValuesAndKeepsTheHostsAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        foreach (var (skill, before, _) in SkillEnergyAndShieldDecreaseUpdatePlugIn.Energy)
        {
            Energy(configuration, (short)skill).MinimumValue = before;
        }

        foreach (var value in ShieldValues(configuration))
        {
            value.Value = MathF.Round(value.Value * 100);
        }

        var update = new SkillEnergyAndShieldDecreaseUpdatePlugIn();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        AssertValues(configuration);

        var hosts = Energy(configuration, (short)SkillEnergyAndShieldDecreaseUpdatePlugIn.Energy[0].Skill);
        hosts.MinimumValue = 450;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(hosts.MinimumValue, Is.EqualTo(450));
    }

    private static AttributeRequirement Energy(GameConfiguration configuration, short skill)
        => configuration.Skills.Single(s => s.Number == skill).Requirements.Single(r => r.Attribute == Stats.TotalEnergy);

    private static List<SimpleElement> ShieldValues(GameConfiguration configuration)
        => configuration.ItemOptions.SelectMany(d => d.PossibleOptions).Distinct().SelectMany(o => o.LevelDependentOptions)
            .Where(l => l.PowerUpDefinition?.TargetAttribute == Stats.ShieldDecreaseRateIncrease)
            .Select(l => l.PowerUpDefinition!.Boost!.ConstantValue).ToList();

    private static void AssertValues(GameConfiguration configuration)
    {
        Assert.Multiple(() =>
        {
            foreach (var (skill, _, now) in SkillEnergyAndShieldDecreaseUpdatePlugIn.Energy)
            {
                Assert.That(Energy(configuration, (short)skill).MinimumValue, Is.EqualTo(now), skill.ToString());
            }

            var shares = ShieldValues(configuration).Select(v => v.Value).ToList();
            Assert.That(shares, Has.Count.EqualTo(14), "the weapon and the staff option, seven levels each");
            Assert.That(shares, Has.All.InRange(0.029f, 0.171f));
        });
    }
}
