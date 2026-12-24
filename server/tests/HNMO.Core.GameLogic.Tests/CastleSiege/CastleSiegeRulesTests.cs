// <copyright file="CastleSiegeRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Views.CastleSiege;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the timetable and the formulas of the castle siege.</summary>
[TestFixture]
internal class CastleSiegeRulesTests : CastleSiegeTestBase
{
    /// <summary>The week (SMS-17), with the exact beginnings of some states.</summary>
    /// <param name="day">The day.</param>
    /// <param name="time">The time.</param>
    /// <param name="state">The state.</param>
    /// <param name="hours">How long it still lasts.</param>
    [TestCase(DayOfWeek.Sunday, "12:00", CastleSiegeState.RegisterGuild, 36)]
    [TestCase(DayOfWeek.Monday, "00:00", CastleSiegeState.RegisterGuild, 24)]
    [TestCase(DayOfWeek.Monday, "08:00", CastleSiegeState.RegisterGuild, 16)]
    [TestCase(DayOfWeek.Tuesday, "00:00", CastleSiegeState.Idle2, 24)]
    [TestCase(DayOfWeek.Wednesday, "15:00", CastleSiegeState.RegisterMark, 9)]
    [TestCase(DayOfWeek.Thursday, "12:00", CastleSiegeState.Idle3, 12)]
    [TestCase(DayOfWeek.Friday, "00:00", CastleSiegeState.Notify, 42)]
    [TestCase(DayOfWeek.Friday, "00:01", CastleSiegeState.Notify, 41.98)]
    [TestCase(DayOfWeek.Saturday, "18:30", CastleSiegeState.Ready, 1.5)]
    [TestCase(DayOfWeek.Saturday, "20:30", CastleSiegeState.Start, 1.5)]
    [TestCase(DayOfWeek.Saturday, "22:02", CastleSiegeState.End, 0.05)]
    [TestCase(DayOfWeek.Saturday, "22:10", CastleSiegeState.RegisterGuild, 49.83)]
    public void Week(DayOfWeek day, string time, CastleSiegeState state, double hours)
    {
        var period = CastleSiegePeriod.FindUsual(CreateSchedule(), At(day, time));
        Assert.That((period.State, (period.End - At(day, time)).TotalHours), Is.EqualTo((state, hours)).Within(0.01).Percent.Or.Matches<(CastleSiegeState State, double Hours)>(x => x.State == state && Math.Abs(x.Hours - hours) < 0.01));
        Assert.That(period.Start, Is.LessThanOrEqualTo(At(day, time)));
    }

    /// <summary>The next battle, and no timetable.</summary>
    [Test]
    public void NextStart()
    {
        Assert.That(CastleSiegePeriod.FindNextStart(CreateSchedule(), CastleSiegeState.Start, At(DayOfWeek.Sunday, "12:00")), Is.EqualTo(At(DayOfWeek.Saturday, "20:00")));
        Assert.That(CastleSiegePeriod.FindNextStart(CreateSchedule(), CastleSiegeState.Start, At(DayOfWeek.Saturday, "20:00")), Is.EqualTo(At(DayOfWeek.Saturday, "20:00").AddDays(7)));
        Assert.That(CastleSiegePeriod.FindNextStart([], CastleSiegeState.Start, At(DayOfWeek.Sunday, "12:00")), Is.Null);
    }

    /// <summary>A timetable needs two states, and each state and each time only once.</summary>
    [Test]
    public void PossibleTimetables()
    {
        var schedule = CreateSchedule();
        Assert.That(CastleSiegePeriod.IsPossible(schedule), Is.True);
        Assert.That(CastleSiegePeriod.IsPossible(schedule.Take(1)), Is.False);
        Assert.That(CastleSiegePeriod.IsPossible(schedule.Take(2)), Is.True);
        Assert.That(CastleSiegePeriod.IsPossible([.. schedule, new Model.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Monday, Hour = 1 }]), Is.False);
        schedule[1].DayOfWeek = DayOfWeek.Sunday;
        Assert.That(CastleSiegePeriod.IsPossible(schedule), Is.False);
    }

    /// <summary>The raw timetable, and what follows each state.</summary>
    [Test]
    public void NextPeriods()
    {
        var schedule = CreateSchedule();
        Assert.That(CastleSiegePeriod.Find(schedule, At(DayOfWeek.Sunday, "12:00")), Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.Idle1, At(DayOfWeek.Sunday, "00:00"), At(DayOfWeek.Monday, "00:00"))));
        Assert.That(CastleSiegePeriod.FindUsual(schedule, At(DayOfWeek.Monday, "08:00")).Start, Is.EqualTo(At(DayOfWeek.Saturday, "22:05").AddDays(-7)));
        var period = CastleSiegePeriod.Find(schedule, At(DayOfWeek.Saturday, "22:00"));
        var cycle = period.GetNext(schedule, false);
        Assert.That(cycle, Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.EndCycle, At(DayOfWeek.Saturday, "22:05"), At(DayOfWeek.Saturday, "22:05"))));
        Assert.That(cycle.GetNext(schedule, false), Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.RegisterGuild, At(DayOfWeek.Saturday, "22:05"), At(DayOfWeek.Tuesday, "00:00").AddDays(7))));

        // A state which was forced lasts as long as usual, and so do the next ones until the week is over.
        period = CastleSiegePeriod.Shift(schedule, CastleSiegeState.Ready, At(DayOfWeek.Wednesday, "10:00"));
        var next = new List<(CastleSiegeState, DateTime)>();
        for (var i = 0; i < 5; i++)
        {
            next.Add((period.State, period.End));
            period = period.GetNext(schedule, true);
        }

        Assert.That(next, Is.EqualTo(new[]
        {
            (CastleSiegeState.Ready, At(DayOfWeek.Wednesday, "12:00")), (CastleSiegeState.Start, At(DayOfWeek.Wednesday, "14:00")), (CastleSiegeState.End, At(DayOfWeek.Wednesday, "14:05")),
            (CastleSiegeState.EndCycle, At(DayOfWeek.Wednesday, "14:05")), (CastleSiegeState.RegisterGuild, At(DayOfWeek.Tuesday, "00:00").AddDays(7)),
        }));
    }

    /// <summary>An hour which the clock leaves out, and a usual one.</summary>
    [Test]
    public void MissingHour()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        Assert.That(CastleSiegePeriod.ToUtc(new(2026, 10, 4, 2, 30, 0), zone), Is.EqualTo(new DateTime(2026, 10, 3, 16, 30, 0)));
        Assert.That(CastleSiegePeriod.ToUtc(new(2026, 10, 4, 3, 30, 0), zone), Is.EqualTo(new DateTime(2026, 10, 3, 16, 30, 0)));
    }

    /// <summary>The score (RSS-22), and that it can't be too high.</summary>
    /// <param name="marks">The marks.</param>
    /// <param name="members">The members.</param>
    /// <param name="level">The levels of the guild master.</param>
    /// <param name="score">The score.</param>
    [TestCase(120, 38, 615, 791)]
    [TestCase(1, 20, 403, 125)]
    [TestCase(int.MaxValue, 20, 400, int.MaxValue)]
    public void Score(int marks, int members, int level, int score) => Assert.That(CastleSiegeRules.GetScore(marks, members, level), Is.EqualTo(score));

    /// <summary>The price of a repair (RSS-23).</summary>
    /// <param name="number">The kind of structure.</param>
    /// <param name="health">The health.</param>
    /// <param name="maximum">The highest health.</param>
    /// <param name="defense">The level of the defense.</param>
    /// <param name="regeneration">The level of the regeneration.</param>
    /// <param name="price">The price.</param>
    [TestCase(CastleSiegeRules.GateNumber, 1_500_000, 3_500_000, 2, 0, 12_000_000)]
    [TestCase(CastleSiegeRules.StatueNumber, 2_000_000, 5_000_000, 3, 2, 14_000_000)]
    [TestCase(CastleSiegeRules.GateNumber, 1_900_000, 1_900_000, 0, 0, 0)]
    [TestCase(CastleSiegeRules.StatueNumber, 1_500_001, 1_500_000, 0, 1, 1_000_000)]
    public void RepairPrice(short number, int health, int maximum, int defense, int regeneration, long price)
        => Assert.That(CastleSiegeRules.GetRepairPrice(this.Settings, new() { MonsterNumber = number, CurrentHp = health, DefenseLevel = (byte)defense, RegenLevel = (byte)regeneration }, maximum), Is.EqualTo(price));

    /// <summary>A tax is rounded down. Without a rate there is none, and more than the highest rate doesn't count.</summary>
    /// <param name="percent">The rate.</param>
    /// <param name="tax">The tax for 199.</param>
    [TestCase(-1, 0)]
    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(3, 5)]
    [TestCase(4, 5)]
    public void Tax(int percent, long tax) => Assert.That(CastleSiegeRules.GetTax(199, percent), Is.EqualTo(tax));

    /// <summary>The highest health; without the level or the kind there is none.</summary>
    /// <param name="number">The kind of structure.</param>
    /// <param name="level">The level of its life.</param>
    /// <param name="health">The health.</param>
    [TestCase(CastleSiegeRules.GateNumber, 2, 3_500_000)]
    [TestCase(CastleSiegeRules.GateNumber, 3, 0)]
    [TestCase(CastleSiegeRules.StatueNumber, 3, 5_000_000)]
    [TestCase(216, 0, 0)]
    public void MaximumHealth(short number, byte level, int health) => Assert.That(CastleSiegeRules.GetMaximumHealth(this.Settings, number, level), Is.EqualTo(health));

    /// <summary>The taxes which are possible.</summary>
    /// <param name="type">The kind of tax.</param>
    /// <param name="value">The value.</param>
    /// <param name="isValid">Whether it's possible.</param>
    [TestCase(CastleSiegeTaxType.Store, 3u, true)]
    [TestCase(CastleSiegeTaxType.Store, 4u, false)]
    [TestCase(CastleSiegeTaxType.ChaosMachine, 0u, true)]
    [TestCase(CastleSiegeTaxType.ChaosMachine, 259u, false)]
    [TestCase(CastleSiegeTaxType.HuntingZoneEntranceFee, 300_000u, true)]
    [TestCase(CastleSiegeTaxType.HuntingZoneEntranceFee, 300_001u, false)]
    [TestCase(CastleSiegeTaxType.HuntingZoneEntranceFee, 15_000u, true)]
    [TestCase(CastleSiegeTaxType.Undefined, 0u, false)]
    public void ValidTaxes(CastleSiegeTaxType type, uint value, bool isValid) => Assert.That(CastleSiegeRules.IsTaxValid(type, value), Is.EqualTo(isValid));

    /// <summary>A captured castle (SMS-19): the sides swap, and the new owner begins with nothing.</summary>
    [Test]
    public void ChangeOwner()
    {
        var (owner, attacker) = (Guid.NewGuid(), Guid.NewGuid());
        var data = new Model.CastleSiegeData { OwnerGuildId = owner, IsOccupied = true, TaxChaos = 3, TaxStore = 2, TaxHunt = 200_000, TributeMoney = 45_000_000, IsHuntZoneEnabled = true };
        foreach (var (id, side, isMaster) in new[]
        {
            (owner, CastleSiegeJoinSide.Defense, true), (Guid.NewGuid(), CastleSiegeJoinSide.Attack1, true), (Guid.NewGuid(), CastleSiegeJoinSide.Attack2, false), (attacker, CastleSiegeJoinSide.Attack2, true),
        })
        {
            data.Guilds.Add(new Model.CastleSiegeGuild { Id = Guid.NewGuid(), GuildId = id, Side = side, IsAllianceMaster = isMaster });
        }

        Assert.That(CastleSiegeRules.TryChangeOwner(data, CastleSiegeJoinSide.Attack3), Is.False);
        Assert.That(CastleSiegeRules.TryChangeOwner(data, CastleSiegeJoinSide.Defense), Is.False);
        Assert.That(data.TributeMoney, Is.EqualTo(45_000_000));
        Assert.That(CastleSiegeRules.TryChangeOwner(data, CastleSiegeJoinSide.Attack2), Is.True);
        Assert.That((data.OwnerGuildId, data.IsOccupied, data.TaxChaos, data.TaxStore, data.TaxHunt, data.TributeMoney, data.IsHuntZoneEnabled), Is.EqualTo(((Guid?)attacker, true, (byte)0, (byte)0, 0, 0L, false)));
        Assert.That(data.Guilds.Select(x => x.Side), Is.EqualTo(new[] { CastleSiegeJoinSide.Attack2, CastleSiegeJoinSide.Attack1, CastleSiegeJoinSide.Defense, CastleSiegeJoinSide.Defense }));
    }
}
