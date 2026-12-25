// <copyright file="CrywolfRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Crywolf;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.PlugIns;
using HNMO.Pathfinding;

/// <summary>Tests for the numbers and the times of the fight for Crywolf.</summary>
[TestFixture]
internal class CrywolfRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 20, 30, 0, DateTimeKind.Utc);
    private readonly CrywolfEventDefinition _settings = CrywolfEventDefinition.CreateDefault();

    /// <summary>RSS-27: the ranks and their experience.</summary>
    /// <param name="score">The points.</param>
    /// <param name="rank">The expected rank.</param>
    /// <param name="defended">The expected experience after a victory.</param>
    /// <param name="occupied">The expected experience after a defeat.</param>
    [TestCase(0, 0, 0, 0)]
    [TestCase(1000, 0, 0, 0)]
    [TestCase(1001, 1, 200_000, 20_000)]
    [TestCase(3000, 1, 200_000, 20_000)]
    [TestCase(3001, 2, 800_000, 80_000)]
    [TestCase(5000, 2, 800_000, 80_000)]
    [TestCase(5001, 3, 1_200_000, 120_000)]
    [TestCase(10_000, 3, 1_200_000, 120_000)]
    [TestCase(10_001, 4, 1_800_000, 180_000)]
    public void Ranks(int score, int rank, int defended, int occupied)
    {
        Assert.That(this._settings.GetRank(score), Is.EqualTo(rank));
        Assert.That(this._settings.GetExperience(rank, true), Is.EqualTo(defended));
        Assert.That(this._settings.GetExperience(rank, false), Is.EqualTo(occupied));
    }

    /// <summary>While the fortress is lost, jewels are rarer and everyone gets the usual experience.</summary>
    [Test]
    public void DefaultPenalties()
        => Assert.That((this._settings.JewelDropPenaltyPercentage, this._settings.ExperiencePenaltyPercentage), Is.EqualTo((70, 100)));

    /// <summary>Two characters stay visible, and a skill takes the half of a value.</summary>
    [Test]
    public void DefaultCharactersAndLoss()
        => Assert.That((string.Join(' ', this._settings.AlwaysVisibleNpcNumbers), new CrywolfMonsterSkill().DecreasePercentage), Is.EqualTo(("406 407", 50)));

    /// <summary>The client knows the effects by these numbers.</summary>
    [Test]
    public void EffectNumbers()
        => Assert.That(
            Enum.GetNames<CrywolfEffect>().Select(x => $"{x} {(byte)Enum.Parse<CrywolfEffect>(x)}"),
            Is.EqualTo(new[] { "None 0", "AltarEnabled 21", "AltarDisabled 22", "AltarContracted 23", "AltarAttempt 24", "NpcHidden 27" }));

    /// <summary>RSS-28: the barrier has the health of everybody who protects an altar, together.</summary>
    [Test]
    public void Shield()
    {
        Assert.That(CrywolfEventDefinition.GetShieldPercentage([(800, 1000), (400, 1000)]), Is.EqualTo(60));
        Assert.That(CrywolfEventDefinition.GetShieldPercentage([(999, 1000)]), Is.EqualTo(99));
        Assert.That(CrywolfEventDefinition.GetShieldPercentage([(1200, 1000)]), Is.EqualTo(100));
        Assert.That(CrywolfEventDefinition.GetShieldPercentage([]), Is.Zero);
    }

    /// <summary>SMS-24, with the time of answer 148: a fight which another server didn't end counts only for some time.</summary>
    /// <param name="elapsed">The seconds since its beginning.</param>
    /// <param name="isOccupied">Whether the fortress was lost before.</param>
    /// <param name="expected">The expected state.</param>
    [TestCase(0, true, CrywolfOccupationState.War)]
    [TestCase(1365, true, CrywolfOccupationState.War)]
    [TestCase(1366, true, CrywolfOccupationState.Occupied)]
    [TestCase(1366, false, CrywolfOccupationState.Peace)]
    public void OverdueWar(int elapsed, bool isOccupied, CrywolfOccupationState expected)
    {
        Assert.That(this._settings.LongestWar.TotalSeconds, Is.EqualTo(1365));
        var data = new CrywolfData { IsWarRunning = true, WarStart = Now.AddSeconds(-elapsed), IsOccupied = isOccupied };
        Assert.That(CrywolfContext.GetOccupation(data, Now, this._settings.LongestWar), Is.EqualTo(expected));
    }

    /// <summary>The way points: near goals are reached directly, others over the point nearest to the goal, if it's an advantage.</summary>
    /// <param name="x">The column of the monster.</param>
    /// <param name="y">The row of the monster.</param>
    /// <param name="goalX">The column of the goal.</param>
    /// <param name="goalY">The row of the goal.</param>
    /// <param name="nextX">The expected column.</param>
    /// <param name="nextY">The expected row.</param>
    [TestCase(120, 70, 120, 60, 120, 60)]
    [TestCase(120, 70, 120, 59, 120, 58)]
    [TestCase(110, 77, 128, 45, 120, 63)]
    [TestCase(120, 63, 128, 45, 120, 48)]
    [TestCase(105, 50, 120, 50, 120, 52)]
    [TestCase(0, 0, 50, 0, 50, 0)]
    [TestCase(43, 61, 40, 81, 34, 76)]
    [TestCase(20, 114, 0, 100, 22, 102)]
    [TestCase(10, 114, 0, 104, 0, 104)]
    [TestCase(5, 120, 5, 200, 15, 132)]
    [TestCase(5, 118, 5, 200, 15, 132)]
    public void WayPoints(byte x, byte y, byte goalX, byte goalY, byte nextX, byte nextY)
        => Assert.That(CrywolfWayPoints.GetNext(new(x, y), new(goalX, goalY)), Is.EqualTo(new Point(nextX, nextY)));

    /// <summary>All way points are there, each once.</summary>
    [Test]
    public void AllWayPoints()
    {
        Assert.That(CrywolfWayPoints.All, Has.Count.EqualTo(221).And.Unique);
        Assert.That((CrywolfWayPoints.All[0], CrywolfWayPoints.All[100], CrywolfWayPoints.All[220]), Is.EqualTo((new Point(43, 61), new Point(99, 199), new Point(124, 117))));
    }

    /// <summary>The settings which Main has given for the army.</summary>
    [Test]
    public void Army()
    {
        Assert.That(this._settings.MonsterGroups.Select(x => (int)x.WaveNumber), Is.EqualTo(new[] { 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13 }));
        Assert.That(this._settings.IsArmyWave(5), Is.False);
        Assert.That(this._settings.MonsterGroups[9].GetGoal(CrywolfArmyStage.Wait), Is.Null);
        Assert.That(this._settings.MonsterGroups[9].GetGoal(CrywolfArmyStage.Advance), Is.EqualTo(new Point(134, 19)));
        Assert.That(this._settings.MonsterGroups[9].GetGoal(CrywolfArmyStage.AttackGoal), Is.EqualTo(new Point(117, 37)));
        Assert.That(this._settings.Ballistas.Select(x => (x.X, x.Y, x.TargetX, x.TargetY)), Is.EqualTo(new (byte, byte, byte, byte)[]
        {
            (122, 90, 121, 52), (116, 90, 120, 35), (62, 37, 101, 31), (62, 31, 117, 31), (183, 36, 141, 32), (183, 30, 125, 31),
        }));
        Assert.That(this._settings.MonsterSkills.Select(x => (x.MonsterNumber, x.SkillNumber, x.Radius)), Is.EqualTo(new (short, short, int)[]
        {
            (349, 12, 6), (349, 13, 6), (340, 8, 0), (344, 9, 0), (345, 10, 0), (341, 11, 6),
        }));
        Assert.That(this._settings.SkillChance, Is.EqualTo(75));
    }

    /// <summary>Without a fight only the last result counts.</summary>
    [Test]
    public void Occupation()
    {
        Assert.That(CrywolfContext.GetOccupation(null, Now, this._settings.LongestWar), Is.EqualTo(CrywolfOccupationState.Peace));
        Assert.That(CrywolfContext.GetOccupation(new() { WarStart = Now }, Now, this._settings.LongestWar), Is.EqualTo(CrywolfOccupationState.Peace));
        Assert.That(CrywolfContext.GetOccupation(new() { WarStart = Now, IsOccupied = true }, Now, this._settings.LongestWar), Is.EqualTo(CrywolfOccupationState.Occupied));
    }

    /// <summary>It begins on Wednesdays and Saturdays at half past eight, in the time zone of the server.</summary>
    [Test]
    public void Timetable()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(2), "test", "test");
        var wednesday = Now.AddHours(-2);
        Assert.That(this._settings.IsItTimeToStart(wednesday, zone), Is.True);
        Assert.That(this._settings.IsItTimeToStart(wednesday.AddSeconds(5), zone), Is.True);
        Assert.That(this._settings.IsItTimeToStart(wednesday.AddSeconds(6), zone), Is.False);
        Assert.That(this._settings.IsItTimeToStart(wednesday.AddSeconds(-1), zone), Is.False);
        Assert.That(this._settings.IsItTimeToStart(wednesday.AddDays(1), zone), Is.False);
        Assert.That(this._settings.IsItTimeToStart(wednesday.AddDays(3), zone), Is.True);
        Assert.That(this._settings.GetNextStartUtc(wednesday, zone), Is.EqualTo(wednesday));
        Assert.That(this._settings.GetNextStartUtc(wednesday.AddSeconds(1), zone), Is.EqualTo(wednesday.AddDays(3)));
        Assert.That(new CrywolfPlugIn().GetNextStartUtc(wednesday.AddDays(4), zone), Is.EqualTo(wednesday.AddDays(7)));
        Assert.That(new CrywolfEventDefinition().GetNextStartUtc(wednesday, zone), Is.Null);
    }
}
