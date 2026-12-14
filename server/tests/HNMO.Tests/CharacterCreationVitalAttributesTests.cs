// <copyright file="CharacterCreationVitalAttributesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Verifies that newly created characters start at 100% full HP/MP/SD/AG (V1: no 60/61 HP at level 1).
/// </summary>
[TestFixture]
public class CharacterCreationVitalAttributesTests
{
    /// <summary>
    /// FillVitalAttributes sets CurrentHealth equal to MaximumHealth (even when BaseValue &lt; MaximumHealth).
    /// </summary>
    [Test]
    public async ValueTask FillVitalAttributes_SetsLevel1CharacterToFullHealthAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var charClass = player.SelectedCharacter!.CharacterClass!;

        // Ensure MaximumHealth exceeds raw CurrentHealth BaseValue (like Lv1 Dark Wizard 60 vs 61).
        var maxHpDef = charClass.StatAttributes.FirstOrDefault(a => a.Attribute == Stats.MaximumHealth)?.Attribute ?? Stats.MaximumHealth;
        var baseVitDef = charClass.StatAttributes.FirstOrDefault(a => a.Attribute == Stats.BaseVitality)?.Attribute ?? Stats.BaseVitality;
        var rel = player.PersistenceContext.CreateNew<AttributeRelationship>();
        rel.TargetAttribute = maxHpDef;
        rel.InputAttribute = baseVitDef;
        rel.InputOperand = 1.0f;
        rel.InputOperator = InputOperator.Add;
        rel.AggregateType = AggregateType.AddRaw;
        charClass.AttributeCombinations.Add(rel);

        var created = player.PersistenceContext.CreateNew<Character>();
        player.PersistenceContext.InitializeNewCharacter(created, charClass);

        // Negative control: InitializeNewCharacter alone leaves CurrentHealth < MaximumHealth.
        using (var rawAttrs = new ItemAwareAttributeSystem(player.Account!, created, player.GameContext.Configuration))
        {
            Assert.That(rawAttrs[Stats.CurrentHealth], Is.LessThan(rawAttrs[Stats.MaximumHealth]));
        }

        player.PersistenceContext.FillVitalAttributes(player.Account!, created, player.GameContext.Configuration);

        using var attrs = new ItemAwareAttributeSystem(player.Account!, created, player.GameContext.Configuration);
        Assert.That(attrs[Stats.CurrentHealth], Is.EqualTo(attrs[Stats.MaximumHealth]));
        Assert.That(attrs[Stats.CurrentMana], Is.EqualTo(attrs[Stats.MaximumMana]));
    }
}
