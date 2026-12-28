// <copyright file="I461BalanceAndScheduleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>Behavioral tests for the i461 Season 6.3 / Season 9 data and schedule changes.</summary>
[TestFixture]
public sealed class I461BalanceAndScheduleTests
{
    [Test]
    public async Task NewSeasonSixInstall_HasExpectedDefaultsForStickSiegeGateAndIgnoreDefAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        // 3. Castle Siege: RegisterGuild starts Sunday 00:00, Idle1 removed, Idle2 starts Tuesday 00:00
        var scheduleEntries = config.CastleSiegeConfiguration!.StateSchedule;
        Assert.That(scheduleEntries.Any(e => e.State == CastleSiegeState.Idle1), Is.False);
        var registerGuild = scheduleEntries.Single(e => e.State == CastleSiegeState.RegisterGuild);
        Assert.That((registerGuild.DayOfWeek, registerGuild.Hour, registerGuild.Minute), Is.EqualTo((DayOfWeek.Sunday, (byte)0, (byte)0)));
        var schedule = new CastleSiegeSchedule(scheduleEntries, TimeZoneInfo.Utc);
        Assert.That(schedule.GetNextState(CastleSiegeState.Idle1), Is.EqualTo(CastleSiegeState.RegisterGuild));

        // 4. Blood Castle 8 gate stays 650,000 in Season 6.3
        var bc8 = config.Maps.Single(m => m.Number == 52);
        var gate = bc8.MonsterSpawns.Single(s => s.MonsterDefinition?.Number == 131);
        Assert.That(gate.MaximumHealthOverride, Is.EqualTo(650_000));

        // 5. Ignore Def master skills are Rank 8
        Assert.That(config.Skills.Single(s => s.Number == (short)SkillNumber.IncchanceofignoreDef).MasterDefinition!.Rank, Is.EqualTo(8));
        Assert.That(config.Skills.Single(s => s.Number == (short)SkillNumber.IncreaseIgnoreDefChance).MasterDefinition!.Rank, Is.EqualTo(8));
    }

    [Test]
    public async Task Updates_RespectHostCustomizations_MigrateIdle1Siege_AndApplySeason9GateAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        // Simulate old default Castle Siege schedule + persisted siege in Idle1
        var entries = config.CastleSiegeConfiguration!.StateSchedule;
        var registerGuild = entries.Single(e => e.State == CastleSiegeState.RegisterGuild);
        registerGuild.DayOfWeek = DayOfWeek.Monday;
        var oldIdle1 = context.CreateNew<CastleSiegeStateScheduleEntry>();
        oldIdle1.State = CastleSiegeState.Idle1;
        oldIdle1.DayOfWeek = DayOfWeek.Sunday;
        entries.Add(oldIdle1);

        // Simulate old Rank 9 on 371 + learned skill entry on a character
        config.Skills.Single(s => s.Number == (short)SkillNumber.IncchanceofignoreDef).MasterDefinition!.Rank = 9;
        var learned = context.CreateNew<HNMO.Persistence.BasicModel.SkillEntry>();
        learned.Skill = config.Skills.Single(s => s.Number == (short)SkillNumber.IncchanceofignoreDef);
        learned.Level = 5;

        await new CastleSiegeRegistrationScheduleUpdatePlugIn().ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new IgnoreDefenseMasterRankUpdatePlugIn().ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new BloodCastle8GateHealthUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(entries.Any(e => e.State == CastleSiegeState.Idle1), Is.False);
        Assert.That(registerGuild.DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));
        Assert.That(new CastleSiegeSchedule(entries, TimeZoneInfo.Utc).GetNextState(CastleSiegeState.Idle1), Is.EqualTo(CastleSiegeState.RegisterGuild));
        Assert.That(config.Skills.Single(s => s.Number == (short)SkillNumber.IncchanceofignoreDef).MasterDefinition!.Rank, Is.EqualTo(8));
        Assert.That(learned.Level, Is.EqualTo(5));
        var bc8Gate = config.Maps.Single(m => m.Number == 52).MonsterSpawns.Single(s => s.MonsterDefinition?.Number == 131);
        Assert.That(bc8Gate.MaximumHealthOverride, Is.EqualTo(665_000));

        // Customized host schedule is preserved
        registerGuild.DayOfWeek = DayOfWeek.Tuesday;
        entries.Add(oldIdle1);
        await new CastleSiegeRegistrationScheduleUpdatePlugIn().ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(registerGuild.DayOfWeek, Is.EqualTo(DayOfWeek.Tuesday));
    }
}
