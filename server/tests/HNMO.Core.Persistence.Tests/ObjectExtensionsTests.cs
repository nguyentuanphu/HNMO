// <copyright file="ObjectExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Tests the <see cref="ObjectExtensions"/> with the vector REP-04.</summary>
[TestFixture]
public class ObjectExtensionsTests
{
    private static readonly Guid Identifier = Guid.Parse("11111111-1111-7111-8111-111111111111");

    /// <summary>REP-04: The identifier comes from the interface or from a property of this name.</summary>
    [Test]
    public void IdentifierIsFound()
    {
        Assert.That(new Stored.CharacterClass { Id = Identifier }.GetId(), Is.EqualTo(Identifier));
        Assert.That(new AttributeDefinition(Identifier, "Level", string.Empty).GetId(), Is.EqualTo(Identifier));
        Assert.That(new Friend { Id = Identifier }.GetId(), Is.EqualTo(Identifier));
        Assert.That(new { Id = 5 }.GetId(), Is.EqualTo(Guid.Empty), "It has another type.");
        Assert.That(new Account().GetId(), Is.EqualTo(Guid.Empty));
    }

    /// <summary>REP-04: The number is widened.</summary>
    [Test]
    public void NumberIsFound()
    {
        Assert.That(new Stored.CharacterClass { Number = 1 }.GetNumber(), Is.EqualTo(1));
        Assert.That(new BasicModel.ItemDefinition { Id = Identifier, Name = "Kris", Number = 0 }.GetNumber(), Is.Zero);
        Assert.That(new { Number = (byte)0 }.GetNumber(), Is.Zero);
        Assert.That(new { Number = (short)-5 }.GetNumber(), Is.EqualTo(-5));
        Assert.That(new { Number = (ushort)65535 }.GetNumber(), Is.EqualTo(65535));
        Assert.That(new { Number = 70000 }.GetNumber(), Is.EqualTo(70000));
        Assert.That(new { Number = 5L }.GetNumber(), Is.Null);
        Assert.That(new Account().GetNumber(), Is.Null);
    }

    /// <summary>REP-04: The name is the first of several properties.</summary>
    [Test]
    [SetUICulture("vi-VN")]
    public void NameIsFound()
    {
        Assert.That(new Stored.CharacterClass { Name = "Dark Wizard" }.GetName(), Is.EqualTo("Dark Wizard"));
        Assert.That(new BasicModel.ItemDefinition { Name = "Kris" }.GetName(), Is.EqualTo("Kris"));
        Assert.That(new { Description = "d", Designation = "g", Caption = "c", Name = "n" }.GetName(), Is.EqualTo("n"));
        Assert.That(new { Description = "d", Designation = "g", Caption = "c" }.GetName(), Is.EqualTo("c"));
        Assert.That(new { Description = "d", Designation = "g" }.GetName(), Is.EqualTo("g"));
        Assert.That(new { Description = "d" }.GetName(), Is.EqualTo("d"));
        Assert.That(new { Name = 5, Description = "d" }.GetName(), Is.EqualTo("d"), "A name has to be a text.");
        Assert.That(new { Name = new LocalizedString("Blood Castle||vi-VN=Huyết Lâu") }.GetName(), Is.EqualTo("Huyết Lâu"));
        Assert.That(new AttributeDefinition(Identifier, "Level", "Character level").GetName(), Is.EqualTo("Level"));
        Assert.That(new Version(1, 2).GetName(), Is.EqualTo("1.2"));
    }
}
