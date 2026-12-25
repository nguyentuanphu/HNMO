// <copyright file="CastleSiegeAdministrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Guild = HNMO.DataModel.Entities.Guild;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the administration of the castle siege, what all players are told, and its guards.</summary>
[TestFixture]
internal class CastleSiegeAdministrationTests : CastleSiegeTestBase
{
    private CastleSiegeAdministration Administration => this.PlugIn.Administration;

    /// <summary>The numbers of the errors are fixed.</summary>
    [Test]
    public void Errors() => Assert.That(Enum.GetNames<CastleSiegeAdministrationError>(), Is.EqualTo(new[]
    {
        "None", "InvalidState", "NotInitialized", "GuildNameRequired", "GameServerContextRequired", "GuildNotFound", "OwnerChangeDuringBattle", "ResetDuringActiveSiege", "TaxOutOfRange",
        "TaxChangeDuringBattle", "TributeClearDuringBattle", "RegistrationChangeOutsideRegistration", "RegistrationMissing", "GameServerUnavailable", "AllInOneDeploymentRequired", "PlugInInactive",
    }));

    /// <summary>What is refused before the siege is ready.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NotReadyAsync()
    {
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        Assert.That(await this.Administration.GetSnapshotAsync(this.Game).ConfigureAwait(false), Is.Null);
        Assert.That(this.Administration.ForceState(this.Game, (CastleSiegeState)200).Error, Is.EqualTo(CastleSiegeAdministrationError.InvalidState));
        Assert.That(this.Administration.ForceState(this.Game, CastleSiegeState.Start).Error, Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
        Assert.That(await this.SetOwnerAsync(" ").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.GuildNameRequired));
        Assert.That(await this.SetOwnerAsync(null).ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.GuildNameRequired));
        Assert.That(await this.SetOwnerAsync("Nobody").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.GuildNotFound));
        Assert.That(await this.SetOwnerAsync("Lions").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
        Assert.That(await this.SetTaxesAsync(4, 0, 0).ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.TaxOutOfRange));
        Assert.That(await this.SetTaxesAsync(0, 0, 0).ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
        Assert.That((await this.Administration.ResetCycleAsync(this.Game).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
        Assert.That((await this.Administration.ClearTributeAsync(this.Game).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
        Assert.That((await this.Administration.RemoveRegistrationAsync(this.Game, Guid.NewGuid()).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.NotInitialized));
    }

    /// <summary>What is refused during the battle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuringBattleAsync()
    {
        await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:30").ConfigureAwait(false);
        Assert.That(await this.SetOwnerAsync("Lions").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.OwnerChangeDuringBattle));
        Assert.That(await this.SetTaxesAsync(1, 1, 1).ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.TaxChangeDuringBattle));
        Assert.That((await this.Administration.ClearTributeAsync(this.Game).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.TributeClearDuringBattle));
        Assert.That((await this.Administration.RemoveRegistrationAsync(this.Game, Guid.NewGuid()).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.RegistrationChangeOutsideRegistration));
    }

    /// <summary>The week begins anew, but not shortly before, during or shortly after the battle.</summary>
    /// <param name="time">The time on Saturday.</param>
    /// <param name="isRefused">Whether it's refused.</param>
    /// <returns>The task.</returns>
    [TestCase("17:59", false)]
    [TestCase("18:00", true)]
    [TestCase("21:00", true)]
    [TestCase("22:01", true)]
    [TestCase("22:06", false)]
    public async Task ResetAsync(string time, bool isRefused)
    {
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.RegisterAsync((guild.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, time).ConfigureAwait(false);
        var state = this.Siege.State;
        var result = await this.Administration.ResetCycleAsync(this.Game).ConfigureAwait(false);
        Assert.That((result.Error, result.IsSuccess), Is.EqualTo((isRefused ? CastleSiegeAdministrationError.ResetDuringActiveSiege : CastleSiegeAdministrationError.None, !isRefused)));
        Assert.That(this.Siege.Guilds.Count, Is.EqualTo(isRefused ? 1 : 0));
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Has.Count.EqualTo(isRefused ? 1 : 0));
        await this.GoToAsync(DayOfWeek.Saturday, time + ":01").ConfigureAwait(false);
        Assert.That(this.Siege.State, Is.EqualTo(isRefused ? state : CastleSiegeState.Idle1));
    }

    /// <summary>A new owner begins without taxes, and everybody learns it. The same one changes nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewOwnerAsync()
    {
        var (lions, bears) = (await this.AddGuildAsync("Lions").ConfigureAwait(false), await this.AddGuildAsync("Bears").ConfigureAwait(false));
        await this.StoreAsync((x, _) => (x.IsOccupied, x.OwnerGuildId, x.TaxStore, x.TaxChaos, x.TaxHunt, x.TributeMoney, x.IsHuntZoneEnabled) = (true, lions.Id, 3, 2, 1000, 70, true)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00").ConfigureAwait(false);
        var (_, views) = await this.ComeAsync("Far").ConfigureAwait(false);
        var (near, nearViews) = await this.ComeAsync("Near").ConfigureAwait(false);
        await GoAsync(near, this.Castle).ConfigureAwait(false);
        views.TakeLog();
        Assert.That(await this.SetOwnerAsync("Lions").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.None));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.EqualTo(70));
        Assert.That(views.TakeLog(), Is.Empty);
        Assert.That(await this.SetOwnerAsync(" Bears ").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.None));
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That((data.OwnerGuildId, data.TaxStore, data.TaxChaos, data.TaxHunt, data.TributeMoney, data.IsHuntZoneEnabled), Is.EqualTo(((Guid?)bears.Id, (byte)0, (byte)0, 0, 0L, false)));
        Assert.That(this.Siege.OwnerGuildId, Is.EqualTo(bears.Id));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "new tax ChaosMachine 0", "new tax Store 0" }));
        Assert.That(nearViews.TakeLog(), Has.Exactly(3).Items.And.One.Contains("Bears"));
    }

    /// <summary>After the choice of the guilds a new owner defends with its alliance, and the former one doesn't take part.</summary>
    /// <param name="day">The day.</param>
    /// <param name="time">The time.</param>
    /// <param name="isChanged">Whether the sides change.</param>
    /// <returns>The task.</returns>
    [TestCase(DayOfWeek.Friday, "12:00", true)]
    [TestCase(DayOfWeek.Saturday, "19:00", true)]
    [TestCase(DayOfWeek.Saturday, "22:02", false)]
    public async Task NewDefenderAsync(DayOfWeek day, string time, bool isChanged)
    {
        var lions = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        var cubs = await this.AddGuildAsync("Cubs", alliance: lions).ConfigureAwait(false);
        var bears = await this.AddGuildAsync("Bears").ConfigureAwait(false);
        var honey = await this.AddGuildAsync("Honey", alliance: bears).ConfigureAwait(false);
        var wolves = await this.AddGuildAsync("Wolves").ConfigureAwait(false);
        await this.StoreAsync((x, _) => (x.IsOccupied, x.OwnerGuildId) = (true, lions.Id)).ConfigureAwait(false);
        await this.RegisterAsync((bears.Id, 5), (wolves.Id, 3)).ConfigureAwait(false);
        await this.GoToAsync(day, time).ConfigureAwait(false);
        string[] before = ["Bears Attack1", "Cubs Defense", "Honey Attack1", "Lions Defense", "Wolves Attack2"];
        string[] Sides() => [.. this.Siege.Guilds.Select(x => $"{x.GuildName} {x.Side}").Order(StringComparer.Ordinal)];
        Assert.That(Sides(), Is.EqualTo(before));
        Assert.That(await this.SetOwnerAsync("Bears").ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.None));
        Assert.That(Sides(), Is.EqualTo(isChanged ? ["Bears Defense", "Honey Defense", "Wolves Attack2"] : before));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).Guilds, Has.Count.EqualTo(isChanged ? 3 : 5));
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeGuild), false, this.World.Configuration);
        Assert.That((await context.GetAsync<CastleSiegeGuild>().ConfigureAwait(false)).Count(), Is.EqualTo(isChanged ? 3 : 5), "Those who don't take part are deleted.");
        Assert.That(new[] { cubs.Id, honey.Id }, Is.Unique);
    }

    /// <summary>The taxes, the treasury and the registrations are changed, and shown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SnapshotAsync()
    {
        var (lions, bears) = (await this.AddGuildAsync("Lions").ConfigureAwait(false), await this.AddGuildAsync("Bears").ConfigureAwait(false));
        var gone = Guid.NewGuid();
        await this.StoreAsync((x, context) =>
        {
            (x.IsOccupied, x.OwnerGuildId, x.TributeMoney) = (true, lions.Id, 70);
            var gate = context.CreateNew<CastleSiegeNpcState>();
            (gate.MonsterNumber, gate.InstanceId, gate.CurrentHp, gate.DefenseLevel, gate.LifeLevel) = (CastleSiegeRules.GateNumber, 2, 12, 2, 1);
            x.NpcStates.Add(gate);
        }).ConfigureAwait(false);
        await this.RegisterAsync((bears.Id, 5), (gone, 7)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00").ConfigureAwait(false);
        var (_, views) = await this.ComeAsync("Far").ConfigureAwait(false);
        Assert.That(await this.SetTaxesAsync(3, 1, 15_000).ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.None));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "new tax ChaosMachine 3", "new tax Store 1" }));
        var snapshot = (await this.Administration.GetSnapshotAsync(this.Game).ConfigureAwait(false))!;
        Assert.That(
            snapshot with { Registrations = [], Npcs = [] },
            Is.EqualTo(new CastleSiegeAdministrationSnapshot(CastleSiegeState.RegisterMark, At(DayOfWeek.Wednesday, "00:00"), At(DayOfWeek.Thursday, "00:00"), true, lions.Id, "Lions", 3, 1, 15_000, 70, [], []) with { Registrations = [], Npcs = [] }).Using<CastleSiegeAdministrationSnapshot>((a, b) => a.ToString() == b.ToString()));
        Assert.That(snapshot.Registrations, Is.EqualTo(new CastleSiegeRegistrationSnapshot[] { new(bears.Id, "Bears", 5, 1), new(gone, "G1", 7, 2, true) }));
        Assert.That(snapshot.Npcs, Is.EqualTo(new CastleSiegeNpcAdministrationSnapshot[]
        {
            new(CastleSiegeRules.GateNumber, 1, 0, 0, 0, 1_900_000, 1_900_000, true, true), new(CastleSiegeRules.GateNumber, 2, 2, 0, 1, 12, 2_500_000, true, true), new(CastleSiegeRules.StatueNumber, 1, 0, 0, 0, 1_500_000, 1_500_000, true, true),
        }));

        Assert.That((await this.Administration.ClearTributeAsync(this.Game).ConfigureAwait(false)).IsSuccess, Is.True);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.Zero);
        Assert.That((await this.Administration.RemoveRegistrationAsync(this.Game, gone).ConfigureAwait(false)).IsSuccess, Is.True);
        Assert.That((await this.Administration.RemoveRegistrationAsync(this.Game, gone).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.RegistrationMissing));
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Select(x => x.GuildId), Is.EqualTo(new[] { bears.Id }));

        // The name comes from the guild server also when there is only one.
        Assert.That((await this.Administration.GetSnapshotAsync(this.Game).ConfigureAwait(false))!.Registrations, Is.EqualTo(new[] { new CastleSiegeRegistrationSnapshot(bears.Id, "Bears", 5, 1) }));
    }

    /// <summary>As long as nothing is stored, there are no taxes, no money and no health.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingStoredAsync()
    {
        this.Settings.NpcDefinitions.Clear();
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00").ConfigureAwait(false);
        this.Settings.NpcDefinitions.Add(new Model.CastleSiegeNpcDefinition { Id = Guid.NewGuid(), MonsterDefinition = Npc(CastleSiegeRules.GateNumber), InstanceId = 1 });
        var snapshot = (await this.Administration.GetSnapshotAsync(this.Game).ConfigureAwait(false))!;
        Assert.That((snapshot.ChaosTax, snapshot.StoreTax, snapshot.HuntTax, snapshot.TributeMoney), Is.EqualTo(((byte)0, (byte)0, 0, 0L)));
        Assert.That(snapshot.Npcs.Single(), Is.EqualTo(new CastleSiegeNpcAdministrationSnapshot(CastleSiegeRules.GateNumber, 1, 0, 0, 0, 0, 1_900_000, false, false)));
        var (player, views) = await this.ComeAsync("Guest").ConfigureAwait(false);
        this.Siege.ShowTaxRates(player);
        await this.Siege.ShowHuntZoneGuardAsync(player).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "new tax ChaosMachine 0", "new tax Store 0", "hunt zone guard Failed False 0 300000 10000" }));
    }

    /// <summary>Taxes which aren't possible.</summary>
    /// <param name="chaos">The one at the chaos machine.</param>
    /// <param name="store">The one of merchants.</param>
    /// <param name="hunt">The price for the hunting zone.</param>
    /// <returns>The task.</returns>
    [TestCase(-1, 0, 0)]
    [TestCase(0, 4, 0)]
    [TestCase(0, -1, 0)]
    [TestCase(0, 0, 300_001)]
    [TestCase(0, 0, -1)]
    public async Task WrongTaxesAsync(int chaos, int store, int hunt)
    {
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00").ConfigureAwait(false);
        Assert.That(await this.SetTaxesAsync(chaos, store, hunt).ConfigureAwait(false), Is.EqualTo(CastleSiegeAdministrationError.TaxOutOfRange));
    }

    /// <summary>A forced choice of the guilds, which the next states follow. Another server of the same process follows, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForceStateAsync()
    {
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.RegisterAsync((guild.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "12:00").ConfigureAwait(false);
        Assert.That(this.Administration.ForceState(this.Game, CastleSiegeState.Notify).IsSuccess, Is.True);
        Assert.That(this.Siege.State, Is.EqualTo(CastleSiegeState.RegisterGuild));
        await this.GoToAsync(DayOfWeek.Monday, "12:01").ConfigureAwait(false);
        var period = new CastleSiegePeriod(CastleSiegeState.Notify, At(DayOfWeek.Monday, "12:01"), At(DayOfWeek.Wednesday, "06:01"));
        Assert.That((this.Siege.Period, this.Siege.Guilds.Count), Is.EqualTo((period, 1)));

        // The timetable doesn't matter until the week is over.
        this.Settings.StateSchedule.First().Minute = 7;
        await this.GoToAsync(DayOfWeek.Monday, "12:01:02").ConfigureAwait(false);
        Assert.That(this.Siege.Period, Is.EqualTo(period));
        await this.ReplaceGameAsync(1).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "12:01:03").ConfigureAwait(false);
        Assert.That((this.Siege.Period, this.Siege.Guilds.Count), Is.EqualTo((period, 1)));
    }

    /// <summary>Another timetable counts at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherTimetableAsync()
    {
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00").ConfigureAwait(false);
        this.Settings.StateSchedule.Single(x => x.State == CastleSiegeState.Idle3).DayOfWeek = DayOfWeek.Wednesday;
        this.Settings.StateSchedule.Single(x => x.State == CastleSiegeState.Idle3).Hour = 12;
        await this.GoToAsync(DayOfWeek.Wednesday, "12:01").ConfigureAwait(false);
        Assert.That(this.Siege.State, Is.EqualTo(CastleSiegeState.Idle3));
    }

    /// <summary>What all players are told, and when.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnnouncementsAsync()
    {
        await this.GoToAsync(DayOfWeek.Monday, "23:00").ConfigureAwait(false);
        var (_, views) = await this.ComeAsync("Listener").ConfigureAwait(false);
        const string Guilds = "GoldenCenter: Guild masters can register their guilds for the castle siege now.";
        const string Marks = "GoldenCenter: Registered guilds can hand in their Signs of Lord now.";
        const string Date = "GoldenCenter: The castle siege begins on Saturday at 20:00.";
        foreach (var (day, time, expected) in new (DayOfWeek, string, string?)[]
        {
            (DayOfWeek.Monday, "23:29", null), (DayOfWeek.Monday, "23:30", Guilds), (DayOfWeek.Tuesday, "00:00", null), (DayOfWeek.Tuesday, "12:00", null),
            (DayOfWeek.Wednesday, "00:00", Marks), (DayOfWeek.Wednesday, "00:29", null), (DayOfWeek.Wednesday, "00:30", Marks),
            (DayOfWeek.Thursday, "00:00", null), (DayOfWeek.Thursday, "01:59", null), (DayOfWeek.Thursday, "02:00", Date), (DayOfWeek.Friday, "00:00", Date), (DayOfWeek.Friday, "02:00", Date),
            (DayOfWeek.Saturday, "18:00", null), (DayOfWeek.Saturday, "19:29", null), (DayOfWeek.Saturday, "19:30", Soon(30)), (DayOfWeek.Saturday, "19:54", null), (DayOfWeek.Saturday, "19:55", Soon(5)),
            (DayOfWeek.Saturday, "19:55:01", null), (DayOfWeek.Saturday, "19:58", Soon(2)), (DayOfWeek.Saturday, "19:59", Soon(1)), (DayOfWeek.Saturday, "20:00", null),
            (DayOfWeek.Saturday, "20:30", "GoldenCenter: The castle siege is still on for 90 minute(s)."), (DayOfWeek.Saturday, "22:00", null), (DayOfWeek.Saturday, "22:05", Guilds),
        })
        {
            views.TakeLog();
            await this.GoToAsync(day, time).ConfigureAwait(false);
            Assert.That(views.TakeLog().Where(x => x.StartsWith("GoldenCenter", StringComparison.Ordinal)), Is.EqualTo(expected is null ? [] : new[] { expected }), $"{day} {time}");
        }

        static string Soon(int minutes) => $"GoldenCenter: The castle siege begins in {minutes} minute(s).";
    }

    /// <summary>The guardsman and the guard of the hunting zone answer only on the map of the castle.</summary>
    /// <param name="number">The number of the guard.</param>
    /// <param name="isInCastle">Whether they are there.</param>
    /// <param name="expected">What the player sees.</param>
    /// <param name="isSet">Whether the settings name the guards.</param>
    /// <returns>The task.</returns>
    [TestCase((short)224, true, "window CastleSiegeGuardsman")]
    [TestCase((short)220, true, "hunt zone guard Guest False 5000 300000 10000")]
    [TestCase((short)224, false, "window Merchant2")]
    [TestCase((short)220, false, "window Merchant2")]
    [TestCase((short)225, true, "window Merchant2")]
    [TestCase((short)224, true, "window Merchant2", false)]
    [TestCase((short)220, true, "window Merchant2", false)]
    public async Task GuardsAsync(short number, bool isInCastle, string expected, bool isSet = true)
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new CastleSiegeRegistrationGuardsmanTalkPlugIn { Configuration = isSet ? new() { Npc = Npc(224) } : new() });
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new CastleSiegeLandOfTrialsGuardTalkPlugIn { Configuration = isSet ? new() { Npc = Npc(220) } : null });
        Guild guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.StoreAsync((x, _) => (x.IsOccupied, x.OwnerGuildId, x.TaxHunt) = (true, guild.Id, 5000)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "12:00").ConfigureAwait(false);
        var (player, views) = await this.ComeAsync("Tester").ConfigureAwait(false);
        await GoAsync(player, isInCastle ? this.Castle : this.HuntZone).ConfigureAwait(false);
        var definition = Npc(number);
        definition.NpcWindow = NpcWindow.VaultStorage;
        await new HNMO.GameLogic.PlayerActions.TalkNpcAction().TalkToNpcAsync(player, new HNMO.GameLogic.NPC.NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea(), definition, player.CurrentMap!) { Position = player.Position }).ConfigureAwait(false);
        Assert.That(views.TakeLog().Any(x => x == expected), Is.EqualTo(expected != "window Merchant2"));
        Assert.That(player.OpenedNpc?.Definition.Number, Is.EqualTo(number));
    }

    /// <summary>Whoever comes to any map learns the taxes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TaxesAtEntryAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(this.PlugIn);
        await this.StoreAsync((x, _) => (x.IsOccupied, x.OwnerGuildId, x.TaxStore, x.TaxChaos) = (true, Guid.NewGuid(), 2, 1)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "12:00").ConfigureAwait(false);
        var (player, views) = await this.ComeAsync("Tester").ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(this.HuntZone.ExitGates.First()).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("new tax", StringComparison.Ordinal)), Is.EqualTo(new[] { "new tax ChaosMachine 1", "new tax Store 2" }));
    }

    private async Task<CastleSiegeAdministrationError> SetOwnerAsync(string? name) => (await this.Administration.SetOwnerAsync(this.Game, name).ConfigureAwait(false)).Error;

    private async Task<CastleSiegeAdministrationError> SetTaxesAsync(int chaos, int store, int hunt) => (await this.Administration.SetTaxesAsync(this.Game, chaos, store, hunt).ConfigureAwait(false)).Error;
}
