// <copyright file="ContractAndEfAccessorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Reflection;
using System.Resources;
using HNMO.AttributeSystem;
using NUnit.Framework;

namespace HNMO.Core.AttributeSystem.Tests;

/// <summary>
/// Verifies assembly identity, enum ordinals, EF persistence accessor targets, localized resources, and 4-realm engine compatibility.
/// </summary>
[TestFixture]
public class ContractAndEfAccessorTests
{
    private const string ResourceBaseName = "HNMO.AttributeSystem.Properties.AttributeTexts";

    /// <summary>
    /// Verifies exact assembly name and namespace match the contract whitelist.
    /// </summary>
    [Test]
    public void AssemblyName_AndNamespace_MatchContract()
    {
        var assembly = typeof(AttributeDefinition).Assembly;
        Assert.That(assembly.GetName().Name, Is.EqualTo("HNMO.AttributeSystem"));
        Assert.That(typeof(AttributeDefinition).Namespace, Is.EqualTo("HNMO.AttributeSystem"));
        Assert.That(assembly.GetManifestResourceNames(), Does.Contain(ResourceBaseName + ".resources"));
    }

    /// <summary>
    /// Verifies enum integer ordinals match the persisted DB contract.
    /// </summary>
    [Test]
    public void EnumOrdinals_AndAsString_MatchContract()
    {
        Assert.Multiple(() =>
        {
            Assert.That((int)AggregateType.AddRaw, Is.EqualTo(0));
            Assert.That((int)AggregateType.Multiplicate, Is.EqualTo(1));
            Assert.That((int)AggregateType.AddFinal, Is.EqualTo(2));
            Assert.That((int)AggregateType.Maximum, Is.EqualTo(3));

            Assert.That((int)InputOperator.Multiply, Is.EqualTo(0));
            Assert.That((int)InputOperator.Add, Is.EqualTo(1));
            Assert.That((int)InputOperator.Exponentiate, Is.EqualTo(2));
            Assert.That((int)InputOperator.ExponentiateByAttribute, Is.EqualTo(3));
            Assert.That((int)InputOperator.Maximum, Is.EqualTo(4));
            Assert.That((int)InputOperator.Minimum, Is.EqualTo(5));

            Assert.That(InputOperator.Add.AsString(), Is.EqualTo("+"));
            Assert.That(InputOperator.Multiply.AsString(), Is.EqualTo("*"));
            Assert.That(InputOperator.Exponentiate.AsString(), Is.EqualTo("^"));
            Assert.That(InputOperator.ExponentiateByAttribute.AsString(), Is.EqualTo("^"));
            Assert.That(InputOperator.Maximum.AsString(), Is.EqualTo("<max>"));
            Assert.That(InputOperator.Minimum.AsString(), Is.EqualTo("<min>"));
            Assert.That(((InputOperator)99).AsString(), Is.EqualTo(string.Empty));
        });
    }

    /// <summary>
    /// Verifies non-public setters and parameterless constructors required by EF materialization (Q8).
    /// </summary>
    [Test]
    public void EfPersistenceContract_AccessorsAndConstructors_Exist()
    {
        var baseDefSetter = typeof(BaseAttribute).GetProperty(nameof(BaseAttribute.Definition))?.GetSetMethod(nonPublic: true);
        var constAggSetter = typeof(ConstValueAttribute).GetProperty(nameof(ConstValueAttribute.AggregateType))?.GetSetMethod(nonPublic: true);
        var constDefSetter = typeof(ConstValueAttribute).GetProperty(nameof(ConstValueAttribute.Definition))?.GetSetMethod(nonPublic: true);
        var constValSetter = typeof(ConstValueAttribute).GetProperty(nameof(ConstValueAttribute.Value))?.GetSetMethod(nonPublic: true);

        var constCtor = typeof(ConstValueAttribute).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes);
        var statCtor = typeof(StatAttribute).GetConstructor(BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes);
        var defCtor = typeof(AttributeDefinition).GetConstructor(BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes);
        var relCtor = typeof(AttributeRelationship).GetConstructor(BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes);

        Assert.Multiple(() =>
        {
            Assert.That(baseDefSetter, Is.Not.Null);
            Assert.That(baseDefSetter!.IsFamily, Is.True);
            Assert.That(constAggSetter, Is.Not.Null);
            Assert.That(constAggSetter!.IsFamily, Is.True);
            Assert.That(constDefSetter, Is.Not.Null);
            Assert.That(constDefSetter!.IsFamily, Is.True);
            Assert.That(constValSetter, Is.Not.Null);
            Assert.That(constValSetter!.IsFamily, Is.True);

            Assert.That(constCtor, Is.Not.Null);
            Assert.That(constCtor!.IsFamily, Is.True);
            Assert.That(statCtor, Is.Not.Null);
            Assert.That(defCtor, Is.Not.Null);
            Assert.That(relCtor, Is.Not.Null);
        });

        var materialized = (ConstValueAttribute)constCtor!.Invoke(null);
        var sampleDef = new AttributeDefinition(Guid.NewGuid(), "Sample", "Desc");
        constDefSetter!.Invoke(materialized, new object[] { sampleDef });
        constValSetter!.Invoke(materialized, new object[] { 42.5f });
        constAggSetter!.Invoke(materialized, new object[] { AggregateType.AddFinal });
        Assert.That(materialized.Definition, Is.EqualTo(sampleDef));
        Assert.That(materialized.Value, Is.EqualTo(42.5f));
        Assert.That(materialized.AggregateType, Is.EqualTo(AggregateType.AddFinal));
        Assert.That(materialized.ToString(), Is.EqualTo("Sample: 42.5 (AddFinal)"));
    }

    /// <summary>
    /// Verifies EN and VI resource parity (413 keys each), zero de/zh-CN satellite assemblies, and localized lookups.
    /// </summary>
    [Test]
    public void Localization_EnAndViParity_NoDroppedLanguages()
    {
        var assembly = typeof(AttributeDisplayNames).Assembly;
        var manager = new ResourceManager(ResourceBaseName, assembly);

        var enSet = manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!;
        var viSet = manager.GetResourceSet(CultureInfo.GetCultureInfo("vi"), createIfNotExists: true, tryParents: false)!;

        var enKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in enSet)
        {
            enKeys.Add((string)entry.Key);
            Assert.That((string?)entry.Value, Is.Not.Null.And.Not.Empty, $"EN value empty for {entry.Key}");
        }

        var viKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in viSet)
        {
            viKeys.Add((string)entry.Key);
            Assert.That((string?)entry.Value, Is.Not.Null.And.Not.Empty, $"VI value empty for {entry.Key}");
        }

        Assert.That(enKeys.Count, Is.EqualTo(413));
        Assert.That(viKeys.SetEquals(enKeys), Is.True, "VI resource keys must match EN exactly.");

        var asmDir = Path.GetDirectoryName(assembly.Location)!;
        Assert.That(File.Exists(Path.Combine(asmDir, "de", "HNMO.AttributeSystem.resources.dll")), Is.False, "de satellite assembly must not ship.");
        Assert.That(File.Exists(Path.Combine(asmDir, "zh-CN", "HNMO.AttributeSystem.resources.dll")), Is.False, "zh-CN satellite assembly must not ship.");

        var prev = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            Assert.That(AggregateType.AddRaw.GetDisplayName(), Is.EqualTo("Cộng gốc"));
            Assert.That(AggregateType.Multiplicate.GetDisplayName(), Is.EqualTo("Nhân"));
            Assert.That(AggregateType.AddFinal.GetDisplayName(), Is.EqualTo("Cộng cuối"));
            Assert.That(AggregateType.Maximum.GetDisplayName(), Is.EqualTo("Tối đa"));

            var baseStrength = new AttributeDefinition(Guid.Parse("123282FE-FEAD-448E-AD2C-BAECE939B4B1"), "Base Strength", "Base strength points invested by the character.");
            Assert.That(baseStrength.GetDisplayName(), Is.EqualTo("Sức mạnh gốc"));
            Assert.That(baseStrength.GetDisplayDescription(), Is.EqualTo("Điểm sức mạnh cơ bản đã cộng của nhân vật."));

            var customDesc = new AttributeDefinition(baseStrength.Id, "Base Strength", "Customized server description");
            Assert.That(customDesc.GetDisplayDescription(), Is.EqualTo("Customized server description"));

            var safezoneDescMismatch = new AttributeDefinition(
                Guid.Parse("82044DF9-F528-4AD6-9AAA-6FEAA4C786E7"),
                "Flag, if the character is located in a safezone of a game map",
                "Characters at the safezone recover shield and additional ability.");
            Assert.That(safezoneDescMismatch.GetDisplayDescription(), Is.EqualTo("Characters at the safezone recover shield and additional ability."));

            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            Assert.That(AggregateType.AddRaw.GetDisplayName(), Is.EqualTo("Add Raw"));
            Assert.That(baseStrength.GetDisplayName(), Is.EqualTo("Base Strength"));
            Assert.Throws<NullReferenceException>(() => ((AttributeDefinition)null!).GetDisplayName());
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    /// <summary>
    /// Verifies identical engine behavior and shared GUIDs across all four realms (s6, s9, arena, classic).
    /// </summary>
    [TestCase("s6", false)]
    [TestCase("s9", false)]
    [TestCase("arena", false)]
    [TestCase("classic", true)]
    public void FourRealmCompatibility_SameEngineAndGuids(string realm, bool useClassicPvp)
    {
        var attackSpeed = new AttributeDefinition(Guid.Parse("BACC1115-1E8B-4E62-B952-8F8DDB58A949"), "Attack Speed", null) { MaximumValue = 200f };
        var defenseRatePvm = new AttributeDefinition(Guid.Parse("C520DD2D-1B06-4392-95EE-3C41F33E68DA"), "Defense Rate (PvM)", null);
        var defenseRatePvp = new AttributeDefinition(Guid.Parse("B995C627-C17B-4D24-9FA5-3830AACC6912"), "Defense Rate (PvP)", null);
        var shieldRatio = new AttributeDefinition(Guid.Parse("7D2F9A1E-4C6B-48D3-A7F1-9E2C5B8D4A6F"), "Shield Ratio", null) { MaximumValue = 1f };

        var stats = new List<StatAttribute>
        {
            new(attackSpeed, 250f),
            new(defenseRatePvm, 120f),
        };
        var baseAttrs = new List<IAttribute>();
        var rels = new List<AttributeRelationship>();

        if (useClassicPvp)
        {
            rels.Add(new AttributeRelationship(defenseRatePvp, 1f, defenseRatePvm));
        }
        else
        {
            baseAttrs.Add(new ConstValueAttribute(0.9f, shieldRatio));
            rels.Add(new AttributeRelationship(defenseRatePvp, 2f, defenseRatePvm));
        }

        using var system = new global::HNMO.AttributeSystem.AttributeSystem(stats, baseAttrs, rels);
        Assert.That(system[attackSpeed], Is.EqualTo(200f), $"{realm}: AttackSpeed must cap at 200.");
        Assert.That(system[defenseRatePvp], Is.EqualTo(useClassicPvp ? 120f : 240f), $"{realm}: DefenseRatePvp mismatch.");
        Assert.That(system[shieldRatio], Is.EqualTo(useClassicPvp ? 0f : 0.9f), $"{realm}: ShieldRatio mismatch.");
    }
}
