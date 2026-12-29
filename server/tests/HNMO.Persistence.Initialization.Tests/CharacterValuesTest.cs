// <copyright file="CharacterValuesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The character window shows the values which the server fights with.
/// </summary>
[TestFixture]
internal class CharacterValuesTest
{
    /// <summary>
    /// The window shows twice the defense which counts in a hit, with every bonus: also the Panda's, which is added after the
    /// base defense was halved.
    /// </summary>
    [Test]
    public async Task ThePandaCountsInTheShownDefenseAsItCountsInAHitAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var without = CreateAttributes(context, configuration, 4);
        using var with = CreateAttributes(context, configuration, 4, new ItemSpecification(13, 80, 0, false, false, 0, 0));

        var added = with[Stats.DefensePvm] - without[Stats.DefensePvm];
        Assert.That(added, Is.EqualTo(50));
        Assert.That(CharacterValues.Of(with).Defense - CharacterValues.Of(without).Defense, Is.EqualTo(2 * added));
        Assert.That(CharacterValues.Of(without).Defense, Is.EqualTo((int)(without[Stats.DefensePvm] * 2)));
    }

    /// <summary>
    /// Two weapons show the damage of both, since the server doubles the hit.
    /// </summary>
    [Test]
    public async Task TwoWeaponsShowTheDamageOfBothAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var one = CreateAttributes(context, configuration, 4, new ItemSpecification(0, 3, 0, false, false, 0, 0));
        using var two = CreateAttributes(context, configuration, 4, new ItemSpecification(0, 3, 0, false, false, 0, 0), new ItemSpecification(0, 3, 0, false, false, 0, 0));

        Assert.That(two[Stats.HasDoubleWield], Is.GreaterThan(0));
        var single = CharacterValues.Of(one).MaximumPhysicalDamage;
        Assert.That(CharacterValues.Of(two).MaximumPhysicalDamage, Is.EqualTo(single * 1.1).Within(2));
        Assert.That(CharacterValues.Of(two).MaximumPhysicalDamage, Is.EqualTo((int)(two[Stats.MaximumPhysBaseDmg] * 2)));
    }

    /// <summary>
    /// The curse damage is only a Summoner's; every class of both data sets has values which make sense.
    /// </summary>
    /// <param name="classic">Whether the classic data is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EveryClassHasItsValuesAsync(bool classic)
    {
        var (context, configuration) = classic
            ? await TestGameConfiguration.CreateClassicAsync().ConfigureAwait(false)
            : await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        foreach (var characterClass in configuration.CharacterClasses)
        {
            using var attributes = CreateAttributes(context, configuration, characterClass.Number);
            var values = CharacterValues.Of(attributes);
            Assert.Multiple(() =>
            {
                Assert.That(values.MaximumPhysicalDamage, Is.GreaterThan(0).And.GreaterThanOrEqualTo(values.MinimumPhysicalDamage), $"{characterClass.Name}");
                Assert.That(values.Defense, Is.GreaterThan(0), $"{characterClass.Name}");
                Assert.That(values.AttackRate, Is.EqualTo((int)attributes[Stats.AttackRatePvm]), $"{characterClass.Name}");
                Assert.That(values.DefenseRatePvp, Is.EqualTo((int)attributes[Stats.DefenseRatePvp]), $"{characterClass.Name}");
                Assert.That(values.MaximumCurseDamage > 0, Is.EqualTo(attributes[Stats.MinimumCurseBaseDmg] > 0), $"{characterClass.Name}");
            });
        }
    }

    private static ItemAwareAttributeSystem CreateAttributes(IContext context, GameConfiguration configuration, byte classNumber, params ItemSpecification[] items)
    {
        var character = context.CreateNew<Character>();
        character.CharacterClass = configuration.CharacterClasses.First(c => c.Number == classNumber);
        foreach (var stat in character.CharacterClass.StatAttributes)
        {
            var value = stat.Attribute == Stats.BaseStrength || stat.Attribute == Stats.BaseAgility || stat.Attribute == Stats.BaseEnergy ? 300
                : stat.Attribute == Stats.Level ? 200
                : stat.BaseValue;
            character.Attributes.Add(context.CreateNew<StatAttribute>(stat.Attribute, value));
        }

        var attributes = new ItemAwareAttributeSystem(context.CreateNew<Account>(), character, configuration);
        var factory = new ItemPowerUpFactory(NullLogger<ItemPowerUpFactory>.Instance, configuration);
        byte weaponSlot = 0;
        foreach (var specification in items)
        {
            var definition = configuration.Items.First(d => d.Group == specification.Group && d.Number == specification.Number);
            var item = GameMasterItemFactory.CreateItem(definition, specification);
            item.ItemSlot = specification.Group == 13 ? (byte)8 : weaponSlot++;
            item.Durability = Math.Max((byte)1, item.GetMaximumDurabilityOfOnePiece());
            attributes.ItemPowerUps[item] = factory.GetPowerUps(item, attributes).ToList();
        }

        return attributes;
    }
}
