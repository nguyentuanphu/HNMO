// <copyright file="ElementalEffectsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;

/// <summary>
/// Tests the effects of the elemental skills (poison, ice etc.) of a new database.
/// </summary>
[TestFixture]
public class ElementalEffectsDataTest
{
    /// <summary>
    /// Skills with the same elemental effect share one definition, instead of adding the same one for each skill.
    /// </summary>
    [Test]
    public async Task SkillsShareTheSameElementalEffectAsync()
    {
        var (_, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);

        foreach (var (number, target) in new[] { (MagicEffectNumber.Poisoned, Stats.IsPoisoned), (MagicEffectNumber.Iced, Stats.IsIced) })
        {
            var effects = gameConfiguration.MagicEffects
                .Where(e => e.Number == (short)number && e.PowerUpDefinitions.FirstOrDefault()?.TargetAttribute == target)
                .ToList();
            Assert.That(effects, Is.Not.Empty, number.ToString());
            Assert.That(
                effects.GroupBy(e => (e.SubType, e.Duration?.ConstantValue.Value, Chance: e.Chance?.ConstantValue.Value ?? 0)).Where(g => g.Count() > 1),
                Is.Empty,
                number.ToString());
        }
    }
}
