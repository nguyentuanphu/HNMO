// <copyright file="AncientSetAsserts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;

/// <summary>
/// Checks which the tests of ancient sets share.
/// </summary>
internal static class AncientSetAsserts
{
    /// <summary>Asserts that an item and its discriminator name one ancient set, and that no identifier is used twice.</summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    public static void AssertUnique(GameConfiguration gameConfiguration)
    {
        var members = gameConfiguration.ItemSetGroups.SelectMany(set => set.Items).ToList();
        var definitions = gameConfiguration.ItemOptions
            .Where(definition => definition.PossibleOptions.Any(o => o.OptionType == ItemOptionTypes.AncientOption || o.OptionType == ItemOptionTypes.AncientBonus))
            .ToList();
        Assert.Multiple(() =>
        {
            Assert.That(
                members.Where(i => i.AncientSetDiscriminator > 0).Select(i => (i.ItemDefinition!.Group, i.ItemDefinition.Number, i.AncientSetDiscriminator)),
                Is.Unique,
                "item and discriminator");
            Assert.That(members.Select(i => i.GetId()), Is.Unique, "identifiers of the set items");
            Assert.That(gameConfiguration.ItemSetGroups.Select(set => set.GetId()), Is.Unique, "identifiers of the sets");
            Assert.That(definitions.Select(definition => definition.GetId()), Is.Unique, "identifiers of the option definitions");
            Assert.That(definitions.SelectMany(definition => definition.PossibleOptions).Select(option => option.GetId()), Is.Unique, "identifiers of the options");
        });
    }

    /// <summary>Gets the options of the set in their order.</summary>
    /// <param name="set">The set.</param>
    /// <returns>The attributes with their values.</returns>
    public static (AttributeDefinition Attribute, float Value)[] GetOptions(ItemSetGroup set)
        => set.Options!.PossibleOptions
            .OrderBy(o => o.Number)
            .Select(o => (o.PowerUpDefinition!.TargetAttribute!, o.PowerUpDefinition.Boost!.ConstantValue.Value))
            .ToArray();
}
