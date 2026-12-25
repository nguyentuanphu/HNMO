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
    private const string FirstSkills = "Poison*3 IceStorm*3 IceStrike*3 Teleport*2";
    private static readonly RaklionEventDefinition Settings = RaklionEventDefinition.CreateDefault();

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
        => Assert.That((SelupanPattern.Get(Settings, health), SelupanPattern.GetBerserkLevel(Settings, pattern), SelupanPattern.ToState(pattern)), Is.EqualTo((pattern, berserk, state)));

    /// <summary>RSS-30: each pattern has the skills of the ones before.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="skills">The skills.</param>
    [TestCase(1, FirstSkills)]
    [TestCase(2, FirstSkills + " Freeze*2")]
    [TestCase(3, FirstSkills + " Freeze*2")]
    [TestCase(4, FirstSkills + " Freeze*2 Heal*2")]
    [TestCase(5, FirstSkills + " Freeze*2 Heal*2 Summon*2")]
    [TestCase(6, FirstSkills + " Freeze*2 Heal*2 Summon*2")]
    [TestCase(7, FirstSkills + " Freeze*2 Heal*2 Summon*2 Invincibility*2")]
    public void Skills(int pattern, string skills) => Assert.That(string.Join(' ', SelupanPattern.GetSkills(Settings, pattern).Select(x => $"{x.Skill}*{x.Weight}")), Is.EqualTo(skills));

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

    /// <summary>The settings decide about the patterns and when a skill comes; what they don't have is level 0 and the last known state.</summary>
    [Test]
    public void OtherPatterns()
    {
        var settings = new RaklionEventDefinition { PatternHealthThresholds = [90, 30], PatternBerserkLevels = [5], FreezeStartPattern = 3, HealStartPattern = 1, SummonStartPattern = 2, InvincibilityStartPattern = 3 };
        Assert.That(new[] { 91.0, 90, 30 }.Select(x => SelupanPattern.Get(settings, x)), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(new[] { 1, 2 }.Select(x => SelupanPattern.GetBerserkLevel(settings, x)), Is.EqualTo(new[] { 5, 0 }));
        Assert.That(new[] { 1, 2, 3 }.Select(x => string.Join(' ', SelupanPattern.GetSkills(settings, x).Skip(4).Select(y => y.Skill))), Is.EqualTo(new[] { "Heal", "Heal Summon", "Freeze Heal Summon Invincibility" }));
        Assert.That(SelupanPattern.ToState(9), Is.EqualTo(SelupanState.Pattern7));
    }

    /// <summary>The animation of each skill, its number in the data and its factor.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="animation">The animation.</param>
    /// <param name="number">The number; 0 for a skill without damage of its own.</param>
    /// <param name="factor">The factor.</param>
    [TestCase(SelupanSkill.Poison, 34, 250, 2.0f)]
    [TestCase(SelupanSkill.IceStorm, 35, 251, 2.2f)]
    [TestCase(SelupanSkill.IceStrike, 36, 252, 2.3f)]
    [TestCase(SelupanSkill.Fall, 37, 253, 2.5f)]
    [TestCase(SelupanSkill.Summon, 38, 0, 0f)]
    [TestCase(SelupanSkill.Heal, 39, 0, 0f)]
    [TestCase(SelupanSkill.Freeze, 40, 0, 0f)]
    [TestCase(SelupanSkill.Teleport, 41, 0, 0f)]
    [TestCase(SelupanSkill.Invincibility, 42, 0, 0f)]
    public void SkillNumbers(SelupanSkill skill, int animation, short number, float factor)
        => Assert.That(((int)skill, SelupanPattern.GetDamage(skill) ?? default), Is.EqualTo((animation, (number, factor))));

    /// <summary>The values of the states which the clients expect.</summary>
    [Test]
    public void StateNumbers()
    {
        Assert.That(string.Join(' ', Enum.GetValues<RaklionState>().Select(x => $"{(int)x}{x}")), Is.EqualTo("0Idle 1Notify1 2Standby 3Notify2 4Ready 5StartBattle 6Notify3 7CloseGate 8AllUserDie 9Notify4 10End"));
        Assert.That(((int)SelupanState.None, (int)SelupanState.Standby, (int)SelupanState.Pattern1, (int)SelupanState.Pattern7, (int)SelupanState.Dead), Is.EqualTo((0, 1, 2, 8, 9)));
    }

    /// <summary>The stored names and the default of each setting.</summary>
    [Test]
    public void DefaultSettings()
    {
        var settings = new RaklionPlugIn().CreateDefaultConfig();
        var values = typeof(RaklionEventDefinition).GetProperties().ToDictionary(x => x.Name, x => x.GetValue(settings) switch
        {
            TimeSpan time => time.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s",
            System.Collections.IEnumerable list => string.Join(',', list.Cast<object>()),
            var value => $"{value}",
        });
        Assert.That(values, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["RaklionMapNumber"] = "57", ["HatcheryMapNumber"] = "58", ["SpiderEggWaveNumber"] = "1", ["SelupanWaveNumber"] = "2", ["SummonWaveNumber"] = "3",
            ["SpiderEggNotifyCount"] = "5", ["SelupanAppearanceDelay"] = "5s", ["HatcheryCloseDelay"] = "300s", ["HatcheryOpenDelay"] = "43200s", ["HatcheryClosedUntilUtc"] = string.Empty, ["PlayerRemovalDelay"] = "300s",
            ["SelupanSkillDelay"] = "1.5s", ["PatternHealthThresholds"] = "80,60,50,40,20,10", ["PatternBerserkLevels"] = "0,1,2,2,3,4,4", ["BerserkDamagePerLevel"] = "300",
            ["FreezeStartPattern"] = "2", ["HealStartPattern"] = "4", ["SummonStartPattern"] = "5", ["InvincibilityStartPattern"] = "7", ["HealPercentage"] = "5",
            ["TeleportMinimumDistance"] = "3", ["TeleportMaximumDistance"] = "6", ["FreezeDuration"] = "5s", ["InvincibilityDuration"] = "10s", ["AreaSkillRadius"] = "6",
            ["FallRadius"] = "4", ["FallPushDistance"] = "4", ["IceStrikePushDistance"] = "10", ["LimitedPushDistance"] = "2",
            ["FullyPushedCharacterClassNumbers"] = "4,6,7,12,13,16,17", ["IronKnightStabChance"] = "30",
        }));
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
