// <copyright file="CharacterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests the behaviour of characters, their skills and their effects.
/// </summary>
[TestFixture]
internal class CharacterTests
{
    [Test]
    public void CharacterShowsItsName()
    {
        Assert.That(new Character { Name = "Hero" }.ToString(), Is.EqualTo("Hero"));
        Assert.That(new Character().ToString(), Is.Empty);
    }

    /// <summary>DM-038. Definitions are compared by their id.</summary>
    [Test]
    public void ClassFindsItsStats()
    {
        var strength = new AttributeDefinition(Guid.NewGuid(), "Strength", null);
        var energy = new AttributeDefinition(Guid.NewGuid(), "Strength", null);
        StatAttributeDefinition[] stats = [new(), new(strength, 28, true), new(strength, 20, false)];
        var characterClass = new TestCharacterClass(stats);

        Assert.That(characterClass.GetStatAttribute(strength), Is.SameAs(stats[1]));
        Assert.That(characterClass.GetStatAttribute(new(strength.Id, "Other label", null)), Is.SameAs(stats[1]));
        Assert.That(characterClass.GetStatAttribute(energy), Is.Null);
    }

    /// <summary>DM-059 for the values of a skill which are not stored.</summary>
    [Test]
    public void SkillHasTransientValues()
    {
        var transient = typeof(SkillEntry).GetProperties().Where(x => x.IsDefined(typeof(TransientAttribute), false)).Select(x => x.Name);
        Assert.That(transient, Is.EquivalentTo(new[]
        {
            "PowerUps", "PowerUpsPvp", "PowerUpDuration", "PowerUpDurationPvp", "PowerUpChance", "PowerUpChancePvp", "Attributes",
        }));
    }

    /// <summary>DM-044.</summary>
    [Test]
    public void SkillReportsOnlyChangesOfItsLevel()
    {
        var entry = new SkillEntry();
        var reports = new List<(object? Sender, string? Name, int Level)>();
        entry.PropertyChanged += (sender, e) => reports.Add((sender, e.PropertyName, entry.Level));

        foreach (var level in new[] { 0, 5, 5, 10 })
        {
            entry.Level = level;
        }

        Assert.That(reports, Is.EqualTo(new (object?, string?, int)[] { (entry, "Level", 5), (entry, "Level", 10) }));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void ClassesAndSkillsShowTheirNames()
    {
        Assert.That(new CharacterClass { Name = "Wizard||vi=Phù thủy" }.ToString(), Is.EqualTo("Phù thủy"));
        Assert.That(new CharacterClass().ToString(), Is.Empty);
        Assert.That(new Skill { Name = "Lightning||vi=Tia chớp" }.ToString(), Is.EqualTo("Tia chớp"));
        Assert.That(new Skill().ToString(), Is.Null);
    }

    [TestCase(0, "Lightning")]
    [TestCase(-1, "Lightning")]
    [TestCase(1, "Lightning, Level: 1")]
    [TestCase(20, "Lightning, Level: 20")]
    public void SkillEntryShowsItsLevel(int level, string expected)
    {
        Assert.That(new SkillEntry { Skill = new() { Name = "Lightning" }, Level = level }.ToString(), Is.EqualTo(expected));
        Assert.That(new SkillEntry { Level = level }.ToString(), Is.EqualTo(expected["Lightning".Length..]));
    }

    [Test]
    [SetCulture("vi-VN")]
    public void TimedEffectShowsItsEndInTheSameFormEverywhere()
    {
        var effect = new CharacterTimedEffect { EffectNumber = 29, ExpiresAtUtc = new DateTime(2026, 12, 21, 10, 0, 1, DateTimeKind.Utc) };
        Assert.That(effect.ToString(), Is.EqualTo("Effect 29 until 2026-12-21 10:00:01Z"));
    }
}
