// <copyright file="MapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.ComponentModel.DataAnnotations;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Validation;

/// <summary>
/// Tests maps, gates and the areas in which monsters appear.
/// </summary>
[TestFixture]
internal class MapTests
{
    private static readonly GameMapDefinition Map = new() { Number = 1234, Name = "Map A||vi=Bản đồ A" };

    /// <summary>DM-043 for gates.</summary>
    /// <param name="x1">The first x-coordinate.</param>
    /// <param name="y1">The first y-coordinate.</param>
    /// <param name="x2">The second x-coordinate.</param>
    /// <param name="y2">The second y-coordinate.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase(125, 125, 125, 125, "(125, 125)")]
    [TestCase(120, 120, 130, 130, "(120, 120) - (130, 130)")]
    [TestCase(1, 2, 1, 4, "(1, 2) - (1, 4)")]
    [TestCase(1, 2, 3, 2, "(1, 2) - (3, 2)")]
    [TestCase(3, 4, 1, 2, "(3, 4) - (1, 2)")]
    public void GateShowsAPointOrAnArea(byte x1, byte y1, byte x2, byte y2, string expected)
    {
        Assert.That(new Gate { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 }.ToString(), Is.EqualTo(expected));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void MapsAndGatesShowTheirNames()
    {
        Assert.That(Map.ToString(), Is.EqualTo("1234 - Bản đồ A"));
        Assert.That(new GameMapDefinition { Number = 1234, Name = "Map A", Discriminator = 7 }.ToString(), Is.EqualTo("1234 - Map A"));
        Assert.That(new GameMapDefinition().ToString(), Is.EqualTo("0 - "));
        Assert.That(new GameMapTerrainVariant { Number = 2, Description = "Closed" }.ToString(), Is.EqualTo("2: Closed"));
        Assert.That(new ExitGate { Map = Map, X1 = 1, X2 = 1, Y1 = 2, Y2 = 2 }.ToString(), Is.EqualTo("Bản đồ A @ (1, 2)"));
        Assert.That(new ExitGate { X2 = 1 }.ToString(), Is.EqualTo(" @ (0, 0) - (1, 0)"));
        Assert.That(new WarpInfo { Name = "Warp A||vi=Cổng A", Index = 4 }.ToString(), Is.EqualTo("Cổng A"));
        Assert.That(new WarpInfo().ToString(), Is.Null);
    }

    /// <summary>DM-043 for the shape of an area. Its text needs resources which are missing.</summary>
    /// <param name="x2">The second x-coordinate.</param>
    /// <param name="y2">The second y-coordinate.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(10, 20, true)]
    [TestCase(11, 20, false)]
    [TestCase(10, 21, false)]
    [TestCase(20, 10, false)]
    [TestCase(9, 19, false)]
    public void AreaOfOneFieldIsAPoint(byte x2, byte y2, bool expected)
    {
        Assert.That(new MonsterSpawnArea { X1 = 10, Y1 = 20, X2 = x2, Y2 = y2 }.IsPoint(), Is.EqualTo(expected));
    }

    [Test]
    public void OnlyGatesAndSpawnAreasAreMapAreas()
    {
        var types = typeof(IMapArea).Assembly.GetExportedTypes().Where(x => x.IsClass && x.IsAssignableTo(typeof(IMapArea)));
        Assert.That(types, Is.EquivalentTo(new[] { typeof(Gate), typeof(EnterGate), typeof(ExitGate), typeof(MonsterSpawnArea) }));

        IMapArea area = new MonsterSpawnArea();
        (area.X1, area.Y1, area.X2, area.Y2) = (1, 2, 3, 4);
        Assert.That((area.X1, area.Y1, area.X2, area.Y2), Is.EqualTo(((byte)1, (byte)2, (byte)3, (byte)4)));
    }

    /// <summary>DM-045, for both coordinates.</summary>
    /// <param name="first">The first coordinate.</param>
    /// <param name="second">The second coordinate.</param>
    /// <param name="isValid">Whether the area is valid.</param>
    [TestCase(10, 20, true)]
    [TestCase(20, 20, true)]
    [TestCase(25, 20, false)]
    public void SpawnAreaNeedsOrderedCoordinates(byte first, byte second, bool isValid)
    {
        CheckArea(new() { X1 = first, X2 = second }, "X", first, second, isValid);
        CheckArea(new() { Y1 = first, Y2 = second }, "Y", first, second, isValid);
    }

    [Test]
    public void OrderIsCheckedForAllCoordinates()
    {
        var input = new Random(45);
        for (var i = 0; i < 1000; i++)
        {
            var values = new byte[4];
            input.NextBytes(values);
            var area = new MonsterSpawnArea { X1 = values[0], X2 = values[1], Y1 = values[2], Y2 = values[3] };
            string[] expected = [.. values[0] > values[1] ? ["X1"] : Array.Empty<string>(), .. values[2] > values[3] ? ["Y1"] : Array.Empty<string>()];
            Assert.That(Validate(area).Select(x => x.MemberNames.First()), Is.EquivalentTo(expected));
        }
    }

    /// <summary>DM-046.</summary>
    [Test]
    public void OnlyComparableValuesAreChecked()
    {
        var model = new Model { Value = 5 };
        var unknown = Check("DoesNotExist", 5, model);
        Assert.That(unknown!.ErrorMessage, Is.EqualTo("Unknown property: DoesNotExist."));
        Assert.That(unknown.MemberNames, Is.Empty);
        Assert.That(Check("DoesNotExist", null, model)!.ErrorMessage, Is.EqualTo("Unknown property: DoesNotExist."));

        Assert.That(Check(nameof(Model.Limit), null, new() { Limit = 1 }), Is.SameAs(ValidationResult.Success));
        Assert.That(Check(nameof(Model.Limit), 5, model), Is.SameAs(ValidationResult.Success));
        Assert.That(Check(nameof(Model.Limit), new object(), new() { Limit = 1 }), Is.SameAs(ValidationResult.Success));
        Assert.That(Check(nameof(Model.Limit), 5, new() { Limit = 5 }), Is.SameAs(ValidationResult.Success));
    }

    /// <summary>The values are compared as they are. The text does not mention other types, so the exception follows only from its rule.</summary>
    [Test]
    public void NumbersOfOtherTypesAreNotConverted()
    {
        Assert.That(() => Check(nameof(Model.LongLimit), 5, new() { LongLimit = 7 }), Throws.TypeOf<ArgumentException>());
        Assert.That(() => Check(nameof(Model.LongLimit), 7, new() { LongLimit = 5 }), Throws.TypeOf<ArgumentException>());
        Assert.That(Check(nameof(Model.LongLimit), 5L, new() { LongLimit = 7 }), Is.SameAs(ValidationResult.Success));
    }

    [Test]
    public void ErrorNamesThePropertyAsItIsDisplayed()
    {
        var model = new Model { Value = 6, Limit = 5 };
        var results = new List<ValidationResult>();
        Assert.That(Validator.TryValidateObject(model, new(model), results, true), Is.False);
        Assert.That(results.Single().ErrorMessage, Is.EqualTo("'Shown' (6) must be less than or equal to 'Limit' (5)."));
        Assert.That(results.Single().MemberNames, Is.EqualTo(new[] { "Value", "Limit" }));

        var withoutMember = new LessThanOrEqualToAttribute("Limit").GetValidationResult(6, new(model));
        Assert.That(withoutMember!.MemberNames, Is.EqualTo(new[] { string.Empty, "Limit" }));
    }

    [Test]
    public void AttributeKnowsPropertyAndFormat()
    {
        var attribute = new LessThanOrEqualToAttribute("Limit");
        var format = typeof(ValidationAttribute).GetProperty("ErrorMessageString", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(attribute);
        Assert.That(attribute.OtherProperty, Is.EqualTo("Limit"));
        Assert.That(format, Is.EqualTo("{0} must be less than or equal to {1}."));
    }

    private static void CheckArea(MonsterSpawnArea area, string axis, byte first, byte second, bool isValid)
    {
        var results = Validate(area);
        Assert.That(results, Has.Count.EqualTo(isValid ? 0 : 1));
        if (!isValid)
        {
            Assert.That(results[0].ErrorMessage, Is.EqualTo($"'{axis}1' ({first}) must be less than or equal to '{axis}2' ({second})."));
            Assert.That(results[0].MemberNames, Is.EqualTo(new[] { axis + "1", axis + "2" }));
        }
    }

    private static List<ValidationResult> Validate(MonsterSpawnArea area)
    {
        var results = new List<ValidationResult>();
        Assert.That(Validator.TryValidateObject(area, new(area), results, true), Is.EqualTo(results.Count == 0));
        return results;
    }

    private static ValidationResult? Check(string otherProperty, object? value, Model model)
    {
        return new LessThanOrEqualToAttribute(otherProperty).GetValidationResult(value, new(model) { MemberName = nameof(Model.Value) });
    }

    private class Model
    {
        [Display(Name = "Shown")]
        [LessThanOrEqualTo(nameof(Limit))]
        public int Value { get; set; }

        public int? Limit { get; set; }

        public long LongLimit { get; set; }
    }
}
