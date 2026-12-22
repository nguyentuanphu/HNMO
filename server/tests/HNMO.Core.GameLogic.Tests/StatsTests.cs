// <copyright file="StatsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Compares the attributes with the catalog of their names, ids, highest values and descriptions.
/// </summary>
[TestFixture]
internal class StatsTests
{
    [Test]
    public void EveryAttributeIsAsInTheCatalog()
    {
        var actual = Definitions().Select(entry => $"{entry.Name};{entry.Definition.Id};{entry.Definition.Designation};{entry.Definition.MaximumValue?.ToString(CultureInfo.InvariantCulture)};{entry.Definition.Description}");
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("attributes.csv")!);
        var expected = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.That(expected, Has.Length.EqualTo(323));
        Assert.That(actual, Is.EquivalentTo(expected));
    }

    [Test]
    public void IdsAreUnique()
    {
        Assert.That(Definitions().Select(entry => entry.Definition.Id), Is.Unique);
    }

    [Test]
    public void EachResistanceHasItsDamageBonus()
    {
        var names = Definitions().ToDictionary(entry => entry.Definition, entry => entry.Name);
        var pairs = Stats.ElementResistanceToDamageBonus.Select(pair => (names[pair.Key], names[pair.Value]));

        string[] elements = ["Ice", "Poison", "Lightning", "Fire", "Earth", "Wind", "Water"];
        Assert.That(pairs, Is.EquivalentTo(elements.Select(element => ($"{element}Resistance", $"{element}DamageBonus"))));
    }

    private static IEnumerable<(string Name, AttributeDefinition Definition)> Definitions()
        => typeof(Stats).GetProperties().Where(property => property.PropertyType == typeof(AttributeDefinition)).Select(property => (property.Name, (AttributeDefinition)property.GetValue(null)!));
}
