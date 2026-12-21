// <copyright file="SpecVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using HNMO.AttributeSystem;
using NUnit.Framework;

namespace HNMO.Core.AttributeSystem.Tests;

/// <summary>
/// Data-driven test suite covering all 91 vectors from AttributeSystem spec v1.1.
/// </summary>
[TestFixture]
public class SpecVectorTests
{
    private const string FixturePrefix = "HNMO.Core.AttributeSystem.Tests.Fixtures.";

    /// <summary>
    /// Gets all aggregate-types vectors (27).
    /// </summary>
    public static IEnumerable<TestCaseData> AggregateTypeVectors => LoadVectors("aggregate-types.json");

    /// <summary>
    /// Gets all input-operators vectors (24).
    /// </summary>
    public static IEnumerable<TestCaseData> InputOperatorVectors => LoadVectors("input-operators.json");

    /// <summary>
    /// Gets all chained-and-relationships vectors (13).
    /// </summary>
    public static IEnumerable<TestCaseData> ChainedVectors => LoadVectors("chained-and-relationships.json");

    /// <summary>
    /// Gets all edge-case vectors (27).
    /// </summary>
    public static IEnumerable<TestCaseData> EdgeCaseVectors => LoadVectors("edge-cases.json");

    /// <summary>
    /// Confirms the embedded fixtures contain exactly 91 spec vectors.
    /// </summary>
    [Test]
    public void TotalSpecVectorCount_IsNinetyOne()
    {
        var total = AggregateTypeVectors.Count()
            + InputOperatorVectors.Count()
            + ChainedVectors.Count()
            + EdgeCaseVectors.Count();
        Assert.That(total, Is.EqualTo(91));
    }

    /// <summary>
    /// Executes all aggregate-types vectors.
    /// </summary>
    [TestCaseSource(nameof(AggregateTypeVectors))]
    public void AggregateTypeVector(string id, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var input = root.GetProperty("input");
        var expected = root.GetProperty("expected");

        var definition = new AttributeDefinition(Guid.NewGuid(), id, id)
        {
            MaximumValue = ReadNullableFloat(input, "definitionMaximumValue"),
        };
        var innerMax = ReadNullableFloat(input, "innerMaximumValue");
        using var attribute = new ComposableAttribute(definition, AggregateType.AddRaw, innerMax);

        foreach (var elem in input.GetProperty("elements").EnumerateArray())
        {
            var value = ReadFloat(elem.GetProperty("value"));
            var agg = ParseAggregateType(elem.GetProperty("aggregateType").GetString()!);
            attribute.AddElement(new ConstantElement(value, agg));
        }

        AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), attribute.Value, id);
    }

    /// <summary>
    /// Executes all input-operators vectors.
    /// </summary>
    [TestCaseSource(nameof(InputOperatorVectors))]
    public void InputOperatorVector(string id, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var input = root.GetProperty("input");
        var expected = root.GetProperty("expected");

        var inputs = input.GetProperty("inputElements")
            .EnumerateArray()
            .Select(item => (IElement)new ConstantElement(ReadFloat(item)))
            .ToArray();
        var operand = new ConstantElement(ReadFloat(input.GetProperty("inputOperand")));
        var op = ParseInputOperator(input.GetProperty("inputOperator").GetString()!);

        using var element = new AttributeRelationshipElement(inputs, operand, op);
        if (expected.TryGetProperty("throws", out var throwsProp))
        {
            Assert.That(throwsProp.GetString(), Is.EqualTo("InvalidOperationException"));
            Assert.Throws<InvalidOperationException>(() => _ = element.Value);
            return;
        }

        AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), element.Value, id);
    }

    /// <summary>
    /// Executes all chained-and-relationships vectors.
    /// </summary>
    [TestCaseSource(nameof(ChainedVectors))]
    public void ChainedVector(string id, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var input = root.GetProperty("input");
        var expected = root.GetProperty("expected");

        if (id is "CH-10" or "CH-11")
        {
            var e1 = input.GetProperty("element1");
            var e2 = input.GetProperty("element2");
            var elem1 = new ConstantElement(ReadFloat(e1.GetProperty("value")), ParseAggregateType(e1.GetProperty("aggregateType").GetString()!));
            var elem2 = new ConstantElement(ReadFloat(e2.GetProperty("value")), ParseAggregateType(e2.GetProperty("aggregateType").GetString()!));

            if (expected.TryGetProperty("throws", out var throwsProp))
            {
                Assert.That(throwsProp.GetString(), Is.EqualTo("ArgumentException"));
                Assert.Throws<ArgumentException>(() => _ = new CombinedElement(elem1, elem2));
                return;
            }

            var combined = new CombinedElement(elem1, elem2);
            AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), combined.Value, id);
            Assert.That(combined.AggregateType, Is.EqualTo(ParseAggregateType(expected.GetProperty("aggregateType").GetString()!)));
            return;
        }

        var defs = new Dictionary<string, AttributeDefinition>(StringComparer.Ordinal);
        AttributeDefinition GetDef(string name)
        {
            if (!defs.TryGetValue(name, out var def))
            {
                def = new AttributeDefinition(Guid.NewGuid(), name, name);
                defs[name] = def;
            }

            return def;
        }

        var stats = new List<StatAttribute>();
        if (input.TryGetProperty("stat", out var singleStat))
        {
            var statDef = GetDef(singleStat.GetProperty("name").GetString()!);
            statDef.MaximumValue = ReadNullableFloat(singleStat, "definitionMaximumValue");
            stats.Add(new StatAttribute(statDef, ReadFloat(singleStat.GetProperty("initialValue"))));
        }

        if (input.TryGetProperty("stats", out var statsObj))
        {
            foreach (var prop in statsObj.EnumerateObject())
            {
                stats.Add(new StatAttribute(GetDef(prop.Name), ReadFloat(prop.Value)));
            }
        }

        var relationships = new List<AttributeRelationship>();
        if (input.TryGetProperty("relationships", out var relsArr))
        {
            foreach (var rel in relsArr.EnumerateArray())
            {
                var target = GetDef(rel.GetProperty("target").GetString()!);
                var inputAttr = GetDef(rel.GetProperty("input").GetString()!);
                var op = ParseInputOperator(rel.GetProperty("operator").GetString()!);
                var agg = ParseAggregateType(rel.GetProperty("aggregateType").GetString()!);
                if (rel.TryGetProperty("operandAttribute", out var opAttr))
                {
                    relationships.Add(new AttributeRelationship(target, GetDef(opAttr.GetString()!), inputAttr, op, agg));
                }
                else
                {
                    relationships.Add(new AttributeRelationship(target, ReadFloat(rel.GetProperty("operand")), inputAttr, op, agg));
                }
            }
        }

        using var system = new TrackingAttributeSystem(stats, Array.Empty<IAttribute>(), relationships);
        var namedElements = new Dictionary<string, IElement>(StringComparer.Ordinal);
        if (input.TryGetProperty("addedElements", out var addedArr))
        {
            foreach (var item in addedArr.EnumerateArray())
            {
                var element = new SimpleElement(ReadFloat(item.GetProperty("value")), ParseAggregateType(item.GetProperty("aggregateType").GetString()!));
                var target = GetDef(item.GetProperty("target").GetString()!);
                system.AddElement(element, target);
                if (item.TryGetProperty("id", out var elemId))
                {
                    namedElements[elemId.GetString()!] = element;
                }
            }
        }

        if (id == "CH-13")
        {
            var capStat = stats[0];
            AssertFloatBitsEqual(ReadFloat(expected.GetProperty("directStatAttributeValue")), capStat.Value, "CH-13 direct");
            AssertFloatBitsEqual(ReadFloat(expected.GetProperty("systemIndexerQueryCapStat")), system[capStat.Definition], "CH-13 cap");
            AssertFloatBitsEqual(ReadFloat(expected.GetProperty("systemIndexerQueryDerived")), system[GetDef("Derived")], "CH-13 derived");
            return;
        }

        var queryDef = GetDef(input.GetProperty("query").GetString()!);
        if (expected.TryGetProperty("initialValue", out var initialExpected))
        {
            AssertFloatBitsEqual(ReadFloat(initialExpected), system[queryDef], $"{id} initial");
        }

        if (input.TryGetProperty("mutations", out var mutations))
        {
            foreach (var mutation in mutations.EnumerateArray())
            {
                if (mutation.TryGetProperty("setStat", out var statName))
                {
                    system[GetDef(statName.GetString()!)] = ReadFloat(mutation.GetProperty("value"));
                }
                else if (mutation.TryGetProperty("removeElement", out var removeId))
                {
                    var target = GetDef(mutation.GetProperty("target").GetString()!);
                    system.RemoveElement(namedElements[removeId.GetString()!], target);
                }
            }
        }

        AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), system[queryDef], id);
        if (expected.TryGetProperty("attributeStillPresentInDictionary", out var stillPresent))
        {
            Assert.That(system.Any(a => a.Definition == queryDef), Is.EqualTo(stillPresent.GetBoolean()));
        }

        if (expected.TryGetProperty("onAttributeRemovedCalled", out var removedCalled))
        {
            Assert.That(system.RemovedAttributes.Count > 0, Is.EqualTo(removedCalled.GetBoolean()));
        }
    }

    /// <summary>
    /// Executes all edge-case vectors.
    /// </summary>
    [TestCaseSource(nameof(EdgeCaseVectors))]
    public void EdgeCaseVector(string id, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var input = root.GetProperty("input");
        var expected = root.GetProperty("expected");

        switch (id)
        {
            case "EDGE-01":
            case "EDGE-02":
            case "EDGE-03":
            case "EDGE-04":
            case "EDGE-05":
            case "EDGE-06":
            case "EDGE-07":
            case "EDGE-08":
            case "EDGE-09":
            case "EDGE-10":
            case "EDGE-10b":
            {
                var def = new AttributeDefinition(Guid.NewGuid(), id, id)
                {
                    MaximumValue = ReadNullableFloat(input, "definitionMaximumValue"),
                };
                using var composable = new ComposableAttribute(def);
                foreach (var elem in input.GetProperty("elements").EnumerateArray())
                {
                    composable.AddElement(new ConstantElement(
                        ReadFloat(elem.GetProperty("value")),
                        ParseAggregateType(elem.GetProperty("aggregateType").GetString()!)));
                }

                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), composable.Value, id);
                break;
            }

            case "EDGE-11":
            case "EDGE-11b":
            case "EDGE-12":
            case "EDGE-13":
            {
                var element = new SimpleElement(ReadFloat(input.GetProperty("initialValue")));
                var raised = false;
                element.ValueChanged += (_, _) => raised = true;
                element.Value = ReadFloat(input.GetProperty("assignValue"));
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("storedValue")), element.Value, id);
                Assert.That(raised, Is.EqualTo(expected.GetProperty("valueChangedRaised").GetBoolean()));
                break;
            }

            case "EDGE-14":
            case "EDGE-14b":
            case "EDGE-15":
            case "EDGE-16":
            {
                var stat = new StatAttribute(new AttributeDefinition(Guid.NewGuid(), id, id), ReadFloat(input.GetProperty("initialValue")));
                var raised = false;
                stat.ValueChanged += (_, _) => raised = true;
                stat.Value = ReadFloat(input.GetProperty("assignValue"));
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("storedValue")), stat.Value, id);
                Assert.That(raised, Is.EqualTo(expected.GetProperty("valueChangedRaised").GetBoolean()));
                break;
            }

            case "EDGE-17":
            {
                using var system = new global::HNMO.AttributeSystem.AttributeSystem(
                    Array.Empty<StatAttribute>(),
                    Array.Empty<IAttribute>(),
                    Array.Empty<AttributeRelationship>());
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), system[null!], "EDGE-17 null");
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), system.GetValueOfAttribute(new AttributeDefinition(Guid.NewGuid(), "Missing", null)), "EDGE-17 missing");
                break;
            }

            case "EDGE-18":
            {
                var stored = input.GetProperty("storedDefinition");
                var query = input.GetProperty("queryDefinition");
                var storedDef = new AttributeDefinition(Guid.Parse(stored.GetProperty("id").GetString()!), stored.GetProperty("designation").GetString(), null)
                {
                    MaximumValue = ReadNullableFloat(stored, "maximumValue"),
                };
                var queryDef = new AttributeDefinition(Guid.Parse(query.GetProperty("id").GetString()!), query.GetProperty("designation").GetString(), null)
                {
                    MaximumValue = ReadNullableFloat(query, "maximumValue"),
                };
                Assert.That(storedDef.Equals(queryDef), Is.EqualTo(expected.GetProperty("definitionsEqual").GetBoolean()));
                Assert.That(storedDef == queryDef, Is.True);
                Assert.That(storedDef.GetHashCode() == queryDef.GetHashCode(), Is.EqualTo(expected.GetProperty("sameHashCode").GetBoolean()));

                using var system = new global::HNMO.AttributeSystem.AttributeSystem(
                    new[] { new StatAttribute(storedDef, ReadFloat(input.GetProperty("storedValue"))) },
                    Array.Empty<IAttribute>(),
                    Array.Empty<AttributeRelationship>());
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("value")), system[queryDef], id);
                break;
            }

            case "EDGE-19":
            {
                var def = new AttributeDefinition(Guid.NewGuid(), "Target", null);
                using var system = new global::HNMO.AttributeSystem.AttributeSystem(
                    Array.Empty<StatAttribute>(),
                    Array.Empty<IAttribute>(),
                    Array.Empty<AttributeRelationship>());
                system.AddElement(new ConstantElement(ReadFloat(input.GetProperty("initialValue"))), def);
                var result = system.SetStatAttribute(def, ReadFloat(input.GetProperty("setStatValue")));
                Assert.That(result, Is.EqualTo(expected.GetProperty("returnValue").GetBoolean()));
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("resultingValue")), system[def], id);
                break;
            }

            case "EDGE-20":
            {
                var def = new AttributeDefinition(Guid.NewGuid(), "Stat", null);
                using var system = new global::HNMO.AttributeSystem.AttributeSystem(
                    new[] { new StatAttribute(def, 1f) },
                    Array.Empty<IAttribute>(),
                    Array.Empty<AttributeRelationship>());
                Assert.Throws<ArgumentException>(() => system.AddElement(new ConstantElement(ReadFloat(input.GetProperty("addElementValue"))), def));
                break;
            }

            case "EDGE-21":
            {
                // Per spec v1.1 Section 5.5 and vectors/README.md, cyclic graphs have no cycle guard.
                // Adding the closing relationship edge fires ValueChanged immediately during construction,
                // which overflows the stack in-process just like Value evaluation.
                Assert.That(expected.GetProperty("behavior").GetString(), Does.Contain("StackOverflowException"));
                var a = new AttributeDefinition(Guid.NewGuid(), "A", null);
                var b = new AttributeDefinition(Guid.NewGuid(), "B", null);
                var rels = input.GetProperty("relationships");
                Assert.That(rels.GetArrayLength(), Is.EqualTo(2));
                using var acyclic = new global::HNMO.AttributeSystem.AttributeSystem(
                    Array.Empty<StatAttribute>(),
                    Array.Empty<IAttribute>(),
                    new[] { new AttributeRelationship(a, 1f, b) });
                Assert.That(acyclic.GetComposableAttribute(a), Is.Not.Null);
                Assert.That(acyclic.GetComposableAttribute(b), Is.Not.Null);
                TestContext.WriteLine("EDGE-21: cyclic execution (construct closing-edge ValueChanged and Value evaluation) skipped in-process to avoid uncatchable StackOverflowException.");
                break;
            }

            case "EDGE-22":
            {
                var prev = CultureInfo.CurrentUICulture;
                try
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(input.GetProperty("culture").GetString()!);
                    var builtIn = new AttributeDefinition(Guid.NewGuid(), input.GetProperty("designation").GetString(), null);
                    Assert.That(builtIn.GetDisplayName(), Is.EqualTo(expected.GetProperty("displayName").GetString()));
                    var custom = new AttributeDefinition(Guid.NewGuid(), "Custom Strength Label", null);
                    Assert.That(custom.GetDisplayName(), Is.EqualTo("Custom Strength Label"));
                }
                finally
                {
                    CultureInfo.CurrentUICulture = prev;
                }

                break;
            }

            case "EDGE-23":
            {
                var prev = CultureInfo.CurrentUICulture;
                try
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(input.GetProperty("culture").GetString()!);
                    var def = new AttributeDefinition(Guid.NewGuid(), input.GetProperty("designation").GetString(), null);
                    Assert.That(def.GetDisplayName(), Is.EqualTo(expected.GetProperty("displayName").GetString()));
                }
                finally
                {
                    CultureInfo.CurrentUICulture = prev;
                }

                break;
            }

            case "EDGE-24":
            {
                var child = new SimpleElement(ReadFloat(input.GetProperty("initialElementValue")));
                var warm = new ComposableAttribute(new AttributeDefinition(Guid.NewGuid(), "Warm", null));
                warm.AddElement(child);
                var raised = false;
                warm.ValueChanged += (_, _) => raised = true;
                _ = warm.Value; // Warm cache
                warm.Dispose();
                child.Value = ReadFloat(input.GetProperty("newElementValue"));
                Assert.That(raised, Is.EqualTo(expected.GetProperty("valueChangedRaised").GetBoolean()));
                Assert.That(warm.Elements.Contains(child), Is.EqualTo(expected.GetProperty("elementStillInCollection").GetBoolean()));
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("valueWhenWarmCacheBeforeDispose")), warm.Value, "EDGE-24 warm");

                var coldChild = new SimpleElement(ReadFloat(input.GetProperty("initialElementValue")));
                var cold = new ComposableAttribute(new AttributeDefinition(Guid.NewGuid(), "Cold", null));
                cold.AddElement(coldChild);
                cold.Dispose();
                coldChild.Value = ReadFloat(input.GetProperty("newElementValue"));
                AssertFloatBitsEqual(ReadFloat(expected.GetProperty("valueWhenColdCacheBeforeDispose")), cold.Value, "EDGE-24 cold");
                break;
            }

            default:
                Assert.Fail($"Unhandled vector id: {id}");
                break;
        }
    }

    private static IEnumerable<TestCaseData> LoadVectors(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(FixturePrefix + fileName)
            ?? throw new InvalidOperationException($"Missing embedded fixture '{fileName}'.");
        using var doc = JsonDocument.Parse(stream);
        foreach (var vector in doc.RootElement.GetProperty("vectors").EnumerateArray())
        {
            var id = vector.GetProperty("id").GetString()!;
            yield return new TestCaseData(id, vector.GetRawText()).SetName($"{Path.GetFileNameWithoutExtension(fileName)}_{id}");
        }
    }

    private static float? ReadNullableFloat(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return ReadFloat(prop);
    }

    private static float ReadFloat(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString() switch
            {
                "NaN" => float.NaN,
                "Infinity" => float.PositiveInfinity,
                "-Infinity" => float.NegativeInfinity,
                "0.0" => 0.0f,
                "-0.0" => -0.0f,
                var s => float.Parse(s!, CultureInfo.InvariantCulture),
            };
        }

        return (float)element.GetDouble();
    }

    private static AggregateType ParseAggregateType(string value) => value switch
    {
        "AddRaw" => AggregateType.AddRaw,
        "Multiplicate" => AggregateType.Multiplicate,
        "AddFinal" => AggregateType.AddFinal,
        "Maximum" => AggregateType.Maximum,
        var s when s.StartsWith("Unknown_", StringComparison.Ordinal) => (AggregateType)int.Parse(s["Unknown_".Length..], CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"Unknown AggregateType token: {value}"),
    };

    private static InputOperator ParseInputOperator(string value) => value switch
    {
        "Multiply" => InputOperator.Multiply,
        "Add" => InputOperator.Add,
        "Exponentiate" => InputOperator.Exponentiate,
        "ExponentiateByAttribute" => InputOperator.ExponentiateByAttribute,
        "Maximum" => InputOperator.Maximum,
        "Minimum" => InputOperator.Minimum,
        var s when s.StartsWith("Invalid_", StringComparison.Ordinal) => (InputOperator)int.Parse(s["Invalid_".Length..], CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"Unknown InputOperator token: {value}"),
    };

    private static void AssertFloatBitsEqual(float expected, float actual, string label)
    {
        if (float.IsNaN(expected))
        {
            Assert.That(float.IsNaN(actual), Is.True, $"{label}: expected NaN but got {actual}.");
            return;
        }

        var expectedBits = BitConverter.SingleToInt32Bits(expected);
        var actualBits = BitConverter.SingleToInt32Bits(actual);
        Assert.That(actualBits, Is.EqualTo(expectedBits), $"{label}: expected {expected} (0x{expectedBits:X8}) but got {actual} (0x{actualBits:X8}).");
    }

    private sealed class TrackingAttributeSystem : global::HNMO.AttributeSystem.AttributeSystem
    {
        public TrackingAttributeSystem(
            IEnumerable<StatAttribute> statAttributes,
            IEnumerable<IAttribute> baseAttributes,
            IEnumerable<AttributeRelationship> attributeRelationships)
            : base(statAttributes, baseAttributes, attributeRelationships)
        {
        }

        public List<IAttribute> AddedAttributes { get; } = new();

        public List<IAttribute> RemovedAttributes { get; } = new();

        protected override void OnAttributeAdded(IAttribute attribute)
        {
            this.AddedAttributes.Add(attribute);
            base.OnAttributeAdded(attribute);
        }

        protected override void OnAttributeRemoved(IAttribute attribute)
        {
            this.RemovedAttributes.Add(attribute);
            base.OnAttributeRemoved(attribute);
        }
    }
}
