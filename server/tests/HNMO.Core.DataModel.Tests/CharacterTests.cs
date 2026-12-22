// <copyright file="CharacterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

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
    public void TimedEffectShowsItsEndInTheSameFormEverywhere()
    {
        var effect = new CharacterTimedEffect { EffectNumber = 29, ExpiresAtUtc = new DateTime(2026, 12, 21, 10, 0, 1, DateTimeKind.Utc) };
        Assert.That(effect.ToString(), Is.EqualTo("Effect 29 until 2026-12-21 10:00:01Z"));
    }
}
