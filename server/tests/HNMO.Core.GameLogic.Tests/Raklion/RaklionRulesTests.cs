// <copyright file="RaklionRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Raklion;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Raklion;

/// <summary>Tests for the numbers of the event in the hatchery of Raklion.</summary>
[TestFixture]
internal class RaklionRulesTests
{
    private const string FirstSkills = "Poison IceStorm IceStrike Teleport";

    /// <summary>RSS-29: the less health, the angrier.</summary>
    /// <param name="health">The health in percent.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="berserk">The level of its rage.</param>
    /// <param name="state">What the clients know.</param>
    [TestCase(100, 1, 0, SelupanState.Pattern1)]
    [TestCase(80.1, 1, 0, SelupanState.Pattern1)]
    [TestCase(80, 2, 1, SelupanState.Pattern2)]
    [TestCase(60, 3, 2, SelupanState.Pattern3)]
    [TestCase(50, 4, 2, SelupanState.Pattern4)]
    [TestCase(40, 5, 3, SelupanState.Pattern5)]
    [TestCase(20, 6, 4, SelupanState.Pattern6)]
    [TestCase(10, 7, 4, SelupanState.Pattern7)]
    [TestCase(0, 7, 4, SelupanState.Pattern7)]
    public void Patterns(double health, int pattern, int berserk, SelupanState state)
        => Assert.That((SelupanPattern.Get(health), SelupanPattern.GetBerserkLevel(pattern), SelupanPattern.ToState(pattern)), Is.EqualTo((pattern, berserk, state)));

    /// <summary>RSS-30: each pattern has the skills of the ones before.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="skills">The skills.</param>
    [TestCase(1, FirstSkills)]
    [TestCase(2, FirstSkills + " Freeze")]
    [TestCase(3, FirstSkills + " Freeze")]
    [TestCase(4, FirstSkills + " Freeze Heal")]
    [TestCase(5, FirstSkills + " Freeze Heal Summon")]
    [TestCase(6, FirstSkills + " Freeze Heal Summon")]
    [TestCase(7, FirstSkills + " Freeze Heal Summon Invincibility")]
    public void Skills(int pattern, string skills) => Assert.That(string.Join(' ', SelupanPattern.GetSkills(pattern)), Is.EqualTo(skills));

    /// <summary>RSS-31: only strong classes are pushed the whole distance.</summary>
    /// <param name="characterClass">The number of the class.</param>
    /// <param name="distance">The distance of the skill.</param>
    /// <param name="expected">The distance for this class.</param>
    [TestCase(6, 10, 10)]
    [TestCase(2, 10, 2)]
    [TestCase(11, 10, 2)]
    [TestCase(17, 10, 10)]
    [TestCase(4, 4, 4)]
    [TestCase(0, 4, 2)]
    [TestCase(0, 1, 1)]
    public void PushDistance(byte characterClass, int distance, int expected)
        => Assert.That(((RaklionEventDefinition)new RaklionPlugIn().CreateDefaultConfig()).GetPushDistance(characterClass, distance), Is.EqualTo(expected));

    /// <summary>The values which the specification gives.</summary>
    [Test]
    public void DefaultSettings()
    {
        var settings = (RaklionEventDefinition)new RaklionPlugIn().CreateDefaultConfig();
        Assert.That(settings.FullyPushedCharacterClassNumbers, Is.EqualTo(new byte[] { 4, 6, 7, 12, 13, 16, 17 }));
        Assert.That((settings.HatcheryMapNumber, settings.RaklionMapNumber, settings.SpiderEggNotifyCount), Is.EqualTo((58, 57, 5)));
        Assert.That((settings.EggWaveNumber, settings.SelupanWaveNumber, settings.SummonWaveNumber), Is.EqualTo((1, 2, 3)));
        Assert.That(
            new[] { settings.SelupanAppearanceDelay, settings.HatcheryCloseDelay, settings.HatcheryOpenDelay, settings.PlayerRemovalDelay, settings.SkillInterval, settings.FreezeDuration, settings.InvincibilityDuration }.Select(x => x.TotalSeconds),
            Is.EqualTo(new[] { 5, 300, 43200, 300, 1.5, 5, 10 }));
        Assert.That((settings.SkillRadius, settings.FallRadius, settings.FallPushDistance, settings.IceStrikePushDistance), Is.EqualTo((6, 4, 4, 10)));
        Assert.That((settings.MinimumTeleportDistance, settings.MaximumTeleportDistance, settings.HealPercentage, settings.DamagePerBerserkLevel), Is.EqualTo((3, 6, 5, 300)));
    }

    /// <summary>Durations have hours from 60 minutes on, and are rounded up.</summary>
    /// <param name="seconds">The duration.</param>
    /// <param name="expected">The numbers in the text.</param>
    [TestCase(43200, "12 0")]
    [TestCase(43141, "12 0")]
    [TestCase(43140, "11 59")]
    [TestCase(3541, "1 0")]
    [TestCase(3540, "59")]
    [TestCase(1, "1")]
    public void Durations(int seconds, string expected)
        => Assert.That(string.Join(' ', System.Text.RegularExpressions.Regex.Matches(RaklionContext.GetText(TimeSpan.FromSeconds(seconds)), "[0-9]+").Select(x => x.Value)), Is.EqualTo(expected));
}
