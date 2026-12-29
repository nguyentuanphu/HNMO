// <copyright file="CastleSiegeContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the week of the castle siege, its guilds and the state which players see.</summary>
[TestFixture]
internal class CastleSiegeContextTests : CastleSiegeTestBase
{
    /// <summary>Only the seasons have a siege (ELT-36, ELT-39).</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isActive">Whether it has one.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, false)]
    [TestCase(RealmKind.Classic, false)]
    public async Task RealmsAsync(RealmKind realm, bool isActive)
    {
        await this.ReplaceGameAsync(0, realm).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:00").ConfigureAwait(false);
        Assert.That(this.Siege is not null, Is.EqualTo(isActive));
    }

    /// <summary>Without settings, a timetable, or if it's switched off, there is no siege.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchedOffAsync()
    {
        foreach (var entry in this.Settings.StateSchedule.Skip(1).ToList())
        {
            this.Settings.StateSchedule.Remove(entry);
        }

        await this.GoToAsync(DayOfWeek.Sunday, "12:00").ConfigureAwait(false);
        Assert.That(this.Siege, Is.Null);
        this.Settings.StateSchedule.Clear();
        CreateSchedule().ForEach(this.Settings.StateSchedule.Add);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        Assert.That(this.Siege, Is.Not.Null);
        this.Settings.Enabled = false;
        Assert.That(this.Siege, Is.Null);
        this.World.Configuration.CastleSiegeConfiguration = null;
        await this.GoToAsync(DayOfWeek.Sunday, "12:02").ConfigureAwait(false);
        Assert.That(this.Siege, Is.Null);
    }

    /// <summary>A whole week: who takes part, and that it's forgotten at the end. Another server follows. Each change is told once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WholeWeekAsync()
    {
        var changes = new Changes();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICastleSiegeStateChangedPlugIn>(changes);
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        var ally = await this.AddGuildAsync("Ally", alliance: owner).ConfigureAwait(false);
        var strong = await this.AddGuildAsync("Strong").ConfigureAwait(false);
        await this.AddGuildAsync("Friend", alliance: strong).ConfigureAwait(false);
        var (even, late) = (await this.AddGuildAsync("Even").ConfigureAwait(false), await this.AddGuildAsync("Late").ConfigureAwait(false));
        var (weak, lazy) = (await this.AddGuildAsync("Weak", 10).ConfigureAwait(false), await this.AddGuildAsync("Lazy").ConfigureAwait(false));
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, owner.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Thursday, "12:00").ConfigureAwait(false);
        this.Settings.MaxAttackingGuilds = 9;
        await this.RegisterAsync((weak.Id, 5), (late.Id, 5), (even.Id, 5), (strong.Id, 9), (ally.Id, 99), (lazy.Id, 0), (Guid.NewGuid(), 50)).ConfigureAwait(false);
        Assert.That(this.Siege.Guilds, Is.Empty);

        await this.GoToAsync(DayOfWeek.Friday, "00:00").ConfigureAwait(false);
        string[] expected = ["Owner Defense 0 True", "Ally Defense 0 False", "Strong Attack1 165 True", "Friend Attack1 165 False", "Late Attack2 145 True", "Even Attack3 145 True"];
        Assert.That(this.Siege.Guilds.Select(Describe), Is.EqualTo(expected));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).Guilds.Select(Describe), Is.EquivalentTo(expected));
        await this.GoToAsync(DayOfWeek.Saturday, "18:00").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:00").ConfigureAwait(false);
        Assert.That((this.Siege.IsEventRunning, ((HNMO.GameLogic.MiniGames.IEventStateProvider)this.Siege).IsSpawnWaveActive(0), this.Siege.Guilds.Count), Is.EqualTo((true, false, 6)));

        var (_, views) = await this.ComeAsync("Guest").ConfigureAwait(false);
        Assert.That(await this.Siege.ChangeOwnerAsync(CastleSiegeJoinSide.None).ConfigureAwait(false), Is.False);
        Assert.That(views.TakeLog(), Is.Empty);
        Assert.That(await this.Siege.ChangeOwnerAsync(CastleSiegeJoinSide.Attack2).ConfigureAwait(false), Is.True);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "new tax ChaosMachine 0", "new tax Store 0" }));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).OwnerGuildId, Is.EqualTo(late.Id));
        Assert.That(this.Siege.OwnerGuildId, Is.EqualTo(late.Id));
        await this.GoToAsync(DayOfWeek.Saturday, "22:04").ConfigureAwait(false);
        Assert.That((this.Siege.IsEventRunning, this.Siege.Guilds.Count), Is.EqualTo((false, 6)));
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds, Is.Empty);
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(changes.Log, Is.EqualTo(new[] { "Idle3 Notify", "Notify Ready", "Ready Start", "Start End", "End EndCycle", "EndCycle RegisterGuild" }));
    }

    /// <summary>Only the first server stores something. The others read it again after ten seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherServerAsync()
    {
        await this.GoToAsync(DayOfWeek.Thursday, "12:00:00").ConfigureAwait(false);
        await this.ReplaceGameAsync(1).ConfigureAwait(false);
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.RegisterAsync((guild.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00:00").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds, Is.Empty);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, guild.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00:01").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00:12").ConfigureAwait(false);
        Assert.That(this.Siege.OwnerGuildId, Is.EqualTo(guild.Id));
        await this.GoToAsync(DayOfWeek.Saturday, "22:10").ConfigureAwait(false);
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>The lowest server which has the map of the castle decides. In the time of the start another one can take it over, but not later.</summary>
    /// <param name="servers">The numbers of the servers, in the order in which they come. A star marks one with the map.</param>
    /// <param name="seconds">The time between them.</param>
    /// <param name="expected">The one which decides.</param>
    /// <returns>The task.</returns>
    [TestCase("3* 1*", 30, 1)]
    [TestCase("3* 1*", 31, 3)]
    [TestCase("0 2*", 10, 2)]
    [TestCase("2* 0", 10, 2)]
    [TestCase("2 1", 10, 1)]
    [TestCase("1* 2*", 1, 1)]
    public async Task DecidingServerAsync(string servers, int seconds, int expected)
    {
        var sieges = new List<(int Id, CastleSiegeContext Siege)>();
        var changes = new Changes();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICastleSiegeStateChangedPlugIn>(changes);
        await this.GoToAsync(DayOfWeek.Thursday, "23:59:00", false).ConfigureAwait(false);
        foreach (var server in servers.Split(' '))
        {
            var id = byte.Parse(server.TrimEnd('*'), System.Globalization.CultureInfo.InvariantCulture);
            this.World.ServerConfiguration.Maps.Clear();
            if (server.EndsWith('*'))
            {
                this.World.ServerConfiguration.Maps.Add(this.Castle);
            }

            this.StartGame(id);
            await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
            sieges.Add((id, this.Siege));
            this.World.Clock.Shift += TimeSpan.FromSeconds(seconds);
        }

        Assert.That(sieges.Where(x => x.Siege.IsDeciding).Select(x => x.Id), Is.EqualTo(new[] { expected }));
        await this.GoToAsync(DayOfWeek.Friday, "00:00:01").ConfigureAwait(false);
        Assert.That(changes.Log, Has.Count.EqualTo(this.Siege.IsDeciding ? 1 : 0));
    }

    /// <summary>A server which begins on Saturday makes the choice up for. A forced battle lasts as long as planned, and so does what follows.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LateAndForcedAsync()
    {
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.RegisterAsync((guild.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "18:30").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds.Select(x => (x.GuildName, x.Side)), Is.EqualTo(new[] { ("Lions", CastleSiegeJoinSide.Attack1) }));
        this.PlugIn.ForceStart();
        await this.GoToAsync(DayOfWeek.Saturday, "18:31").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "18:32").ConfigureAwait(false);
        Assert.That(this.Siege.Period, Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.Start, At(DayOfWeek.Saturday, "18:31"), At(DayOfWeek.Saturday, "20:31"))));
        await this.GoToAsync(DayOfWeek.Saturday, "20:32").ConfigureAwait(false);
        Assert.That(this.Siege.Period, Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.End, At(DayOfWeek.Saturday, "20:31"), At(DayOfWeek.Saturday, "20:36"))));
        await this.GoToAsync(DayOfWeek.Saturday, "22:10").ConfigureAwait(false);
        Assert.That(this.Siege.Period, Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.RegisterGuild, At(DayOfWeek.Saturday, "20:36"), At(DayOfWeek.Tuesday, "00:00").AddDays(7))));
        this.PlugIn.ForceStart();
        await this.GoToAsync(DayOfWeek.Saturday, "22:11").ConfigureAwait(false);
        Assert.That(this.Siege.State, Is.EqualTo(CastleSiegeState.Start));
        Assert.That(this.PlugIn.GetNextStartUtc(this.World.Clock.UtcNow, TimeZoneInfo.Utc), Is.EqualTo(At(DayOfWeek.Saturday, "20:00").AddDays(7)));
    }

    /// <summary>After more than a week without the server it begins with the present state. After a shorter time it goes through all of them.</summary>
    /// <param name="hours">The hours after the end of the state.</param>
    /// <param name="expected">The changes.</param>
    /// <returns>The task.</returns>
    [TestCase(168, "Idle3 Notify, Notify Ready, Ready Start, Start End, End EndCycle, EndCycle RegisterGuild, RegisterGuild Idle2, Idle2 RegisterMark, RegisterMark Idle3, Idle3 Notify")]
    [TestCase(169, "Idle3 Notify")]
    public async Task LongBreakAsync(int hours, string expected)
    {
        var changes = new Changes();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICastleSiegeStateChangedPlugIn>(changes);
        await this.GoToAsync(DayOfWeek.Thursday, "12:00").ConfigureAwait(false);
        this.World.Clock.Shift += TimeSpan.FromHours(12 + hours);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(string.Join(", ", changes.Log), Is.EqualTo(expected));
        Assert.That(this.Siege.Period, Is.EqualTo(new CastleSiegePeriod(CastleSiegeState.Notify, At(DayOfWeek.Friday, "00:00").AddDays(7), At(DayOfWeek.Saturday, "18:00").AddDays(7))));
    }

    /// <summary>What another server reads after a change of the state is there with its next second, everything else after ten seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherServerFollowsAsync()
    {
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.RegisterAsync((guild.Id, 5)).ConfigureAwait(false);

        // Servers with the same storage belong together.
        var reads = this.WatchSaves();
        reads.HasTypedContexts = true;
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Thursday, "23:59:58").ConfigureAwait(false);
        var first = this.Game;
        this.StartGame(1);
        await this.GoToAsync(DayOfWeek.Thursday, "23:59:58").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "00:00:00", false).ConfigureAwait(false);
        await this.PlugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((this.Siege.State, this.Siege.IsDeciding), Is.EqualTo((CastleSiegeState.Notify, false)));
        List<int> counts = [];
        foreach (var second in new[] { 1, 2, 10, 11, 12 })
        {
            await this.GoToAsync(DayOfWeek.Friday, $"00:00:{second:00}", false).ConfigureAwait(false);
            await this.PlugIn.ExecuteTaskAsync(first).ConfigureAwait(false);
            reads.Log.Clear();
            await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
            counts.Add(reads.Log.Count(x => x == nameof(IContext.GetAsync)));
        }

        Assert.That(string.Join(" ", counts), Is.EqualTo("1 0 0 1 0"));
        Assert.That(this.Siege.Guilds, Has.Count.EqualTo(1));
        await first.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A non-deciding server follows a period shift saved by the deciding server even before the old state ends.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NonDecidingServerFollowsLeadingPeriodBeforeStateEndsAsync()
    {
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Thursday, "12:00:00").ConfigureAwait(false);
        var deciding = this.Game;
        this.World.ServerConfiguration.Maps.Clear();
        this.StartGame(1);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((this.Siege.State, this.Siege.IsDeciding), Is.EqualTo((CastleSiegeState.Idle3, false)));

        this.PlugIn.ForceStart();
        await this.PlugIn.ExecuteTaskAsync(deciding).ConfigureAwait(false);
        this.World.Clock.Shift += TimeSpan.FromSeconds(5);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.Siege.State, Is.EqualTo(CastleSiegeState.Start));
        await deciding.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Guilds of a week whose end was missed don't take part any more, and neither do the registrations.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissedEndAsync()
    {
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.RegisterAsync((guild.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds, Has.Count.EqualTo(1));
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        this.World.Clock.Shift += TimeSpan.FromDays(3);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((this.Siege.State, this.Siege.Guilds.Count), Is.EqualTo((CastleSiegeState.RegisterGuild, 0)));
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>One mark is enough. If the guilds are chosen again, the former choice is forgotten.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChosenAgainAsync()
    {
        var (lions, bears) = (await this.AddGuildAsync("Lions").ConfigureAwait(false), await this.AddGuildAsync("Bears").ConfigureAwait(false));
        await this.RegisterAsync((lions.Id, 1)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds.Select(x => (x.GuildName, x.Side)), Is.EqualTo(new[] { ("Lions", CastleSiegeJoinSide.Attack1) }));
        await this.RegisterAsync((bears.Id, 9)).ConfigureAwait(false);
        foreach (var (state, time) in new[] { (CastleSiegeState.Idle3, "12:01"), (CastleSiegeState.Notify, "12:02") })
        {
            Assert.That(this.PlugIn.Administration.ForceState(this.Game, state).IsSuccess, Is.True);
            await this.GoToAsync(DayOfWeek.Friday, time).ConfigureAwait(false);
        }

        Assert.That(this.Siege.Guilds.Select(x => (x.GuildName, x.Side)), Is.EqualTo(new[] { ("Bears", CastleSiegeJoinSide.Attack1), ("Lions", CastleSiegeJoinSide.Attack2) }));
    }

    /// <summary>The choice stays, even if only one guild was chosen. If it was left out, it's made up for before the battle.</summary>
    /// <param name="isLeftOut">Whether the choice was left out.</param>
    /// <param name="expected">The guilds which take part.</param>
    /// <returns>The task.</returns>
    [TestCase(false, "Lions")]
    [TestCase(true, "Bears Lions")]
    public async Task ChoiceStaysAsync(bool isLeftOut, string expected)
    {
        var (lions, bears) = (await this.AddGuildAsync("Lions").ConfigureAwait(false), await this.AddGuildAsync("Bears").ConfigureAwait(false));
        await this.RegisterAsync((lions.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(isLeftOut ? DayOfWeek.Thursday : DayOfWeek.Friday, "12:00").ConfigureAwait(false);
        await this.RegisterAsync((bears.Id, 9)).ConfigureAwait(false);
        Assert.That(this.PlugIn.Administration.ForceState(this.Game, CastleSiegeState.Ready).IsSuccess, Is.True);
        await this.GoToAsync(isLeftOut ? DayOfWeek.Thursday : DayOfWeek.Friday, "12:01").ConfigureAwait(false);
        Assert.That(this.Siege.State, Is.EqualTo(CastleSiegeState.Ready));
        Assert.That(string.Join(' ', this.Siege.Guilds.Select(x => x.GuildName).Order(StringComparer.Ordinal)), Is.EqualTo(expected));
    }

    /// <summary>With the registration the data is read again, and also the first state can be forced.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReadAtRegistrationAsync()
    {
        var reads = this.WatchSaves();
        reads.HasTypedContexts = true;
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00:00").ConfigureAwait(false);
        reads.Log.Clear();
        Assert.That(this.PlugIn.Administration.ForceState(this.Game, CastleSiegeState.Idle1).IsSuccess, Is.True);
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00:01").ConfigureAwait(false);
        Assert.That((this.Siege.State, reads.Log.Count(x => x == nameof(IContext.GetAsync))), Is.EqualTo((CastleSiegeState.Idle1, 0)));
        Assert.That(this.PlugIn.Administration.ForceState(this.Game, CastleSiegeState.RegisterGuild).IsSuccess, Is.True);
        await this.GoToAsync(DayOfWeek.Wednesday, "12:00:02").ConfigureAwait(false);
        Assert.That((this.Siege.State, reads.Log.Count(x => x == nameof(IContext.GetAsync))), Is.EqualTo((CastleSiegeState.RegisterGuild, 1)));
    }

    /// <summary>Nobody has to leave the hunting zone before the battle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StayInHuntZoneAsync()
    {
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, owner.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00").ConfigureAwait(false);
        var (defender, _) = await this.ComeAsync("Defender", 1, GuildPosition.NormalMember).ConfigureAwait(false);
        var (guest, _) = await this.ComeAsync("Guest").ConfigureAwait(false);
        await GoAsync(defender, this.HuntZone).ConfigureAwait(false);
        await GoAsync(guest, this.HuntZone).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "18:00").ConfigureAwait(false);
        await guest.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((defender.CurrentMap?.Definition.Number, guest.CurrentMap?.Definition.Number), Is.EqualTo(((short?)31, (short?)31)));
    }

    /// <summary>What players see: the times, the next battle and the owner.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StatusAsync()
    {
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        Assert.That(await this.Siege.GetStatusAsync().ConfigureAwait(false), Is.EqualTo(new CastleSiegeStatus(
            CastleSiegeState.RegisterGuild, At(DayOfWeek.Saturday, "22:05").AddDays(-7), At(DayOfWeek.Tuesday, "00:00"), At(DayOfWeek.Saturday, "20:00"), string.Empty, string.Empty, TimeSpan.FromHours(16))));
        var (player, views) = await this.ComeAsync("Tester").ConfigureAwait(false);
        await this.Siege.ShowOwnerLogoAsync(player).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "siege logo" }));

        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, owner.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "21:00").ConfigureAwait(false);
        Assert.That(await this.Siege.GetStatusAsync().ConfigureAwait(false), Is.EqualTo(new CastleSiegeStatus(
            CastleSiegeState.Start, At(DayOfWeek.Saturday, "20:00"), At(DayOfWeek.Saturday, "22:00"), At(DayOfWeek.Saturday, "20:00"), "Owner", "M0", TimeSpan.FromHours(1))));
        await this.Siege.ShowOwnerLogoAsync(player).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "siege logo 01" }));
    }

    /// <summary>A command goes to the own side on the battlefield, and only during the battle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CommandAsync()
    {
        var owner = await this.AddGuildAsync("Owner").ConfigureAwait(false);
        await this.AddGuildAsync("Ally", alliance: owner).ConfigureAwait(false);
        var enemy = await this.AddGuildAsync("Enemy").ConfigureAwait(false);
        await this.RegisterAsync((enemy.Id, 5)).ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, owner.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "18:30").ConfigureAwait(false);
        var players = new List<(Player Player, Players.PlayerViews Views)>();
        foreach (var (name, guild, isThere) in new[] { ("Leader", 1u, true), ("Ally", 2u, true), ("Far", 1u, false), ("Enemy", 3u, true), ("Guest", 0u, true) })
        {
            players.Add(await this.ComeAsync(name, guild).ConfigureAwait(false));
            if (isThere)
            {
                await GoAsync(players[^1].Player, this.Castle).ConfigureAwait(false);
            }
        }

        await SendAsync(0).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.Empty);
        await this.GoToAsync(DayOfWeek.Saturday, "20:30").ConfigureAwait(false);
        await SendAsync(0).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.EqualTo(new[] { "Leader", "Ally" }));
        await SendAsync(1).ConfigureAwait(false);
        await SendAsync(2).ConfigureAwait(false);
        await SendAsync(4).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.Empty);
        await SendAsync(3).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.EqualTo(new[] { "Enemy" }));

        // Only one command in a second, and the refused ones count, too.
        await SendAsync(0).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.Empty);
        this.World.Clock.Shift += TimeSpan.FromSeconds(1);
        await SendAsync(0, 7).ConfigureAwait(false);
        await SendAsync(3, command: (CastleSiegeCommandType)3).ConfigureAwait(false);
        await SendAsync(0).ConfigureAwait(false);
        await SendAsync(3).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.Empty);
        this.World.Clock.Shift += TimeSpan.FromSeconds(1);
        await SendAsync(0).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.EqualTo(new[] { "Leader", "Ally" }));
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(999);
        await SendAsync(0).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.Empty);
        this.World.Clock.Shift += TimeSpan.FromMilliseconds(1);
        await SendAsync(0).ConfigureAwait(false);
        Assert.That(GetReceivers(), Is.EqualTo(new[] { "Leader", "Ally" }));

        // Nobody gets anything of an unknown team or an unknown command.
        this.World.Clock.Shift += TimeSpan.FromSeconds(1);
        players.ForEach(x => x.Views.TakeLog());
        await SendAsync(0, 7).ConfigureAwait(false);
        await SendAsync(3, command: (CastleSiegeCommandType)3).ConfigureAwait(false);
        Assert.That(players.SelectMany(x => x.Views.TakeLog()), Has.None.StartsWith("siege command"));

        ValueTask SendAsync(int index, byte team = 6, CastleSiegeCommandType command = CastleSiegeCommandType.Defend) => this.Siege.SendCommandAsync(players[index].Player, team, 10, 20, command);
        string[] GetReceivers() => [.. players.Where(x => x.Views.TakeLog().Contains("siege command 6 10 20 Defend")).Select(x => x.Player.Name)];
    }

    /// <summary>A reward comes with the entry into the world. One which nobody knows any more is removed. The realm doesn't matter.</summary>
    /// <returns>The task.</returns>
    /// <param name="pieces">How many pieces fit on a stack. A stack begins with one.</param>
    [TestCase(1)]
    [TestCase(10)]
    public async Task PendingRewardAsync(byte pieces)
    {
        var saves = this.WatchSaves();
        await this.ReplaceGameAsync(0, RealmKind.Classic).ConfigureAwait(false);
        var (player, views) = await this.ComeAsync("Winner").ConfigureAwait(false);
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = pieces };
        this.World.Configuration.Items.Add(kind);
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration))
        {
            foreach (var (character, item) in new[] { (player.SelectedCharacter!.Id, kind.Id), (Guid.NewGuid(), kind.Id), (player.SelectedCharacter.Id, Guid.NewGuid()) })
            {
                var reward = context.CreateNew<CastleSiegePendingReward>();
                (reward.CharacterId, reward.ItemDefinitionId) = (character, item);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        views.TakeLog();
        var plugIn = new CastleSiegePendingRewardPlugIn();
        await plugIn.PlayerStateChangedAsync(player, PlayerState.NpcDialogOpened, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Is.Empty);
        for (var i = 0; i < 2; i++)
        {
            saves.Log.Clear();
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
            Assert.That(player.Inventory.Items.Select(x => (x.Definition, x.Durability)), Is.EqualTo(new[] { ((HNMO.DataModel.Configuration.Items.ItemDefinition?)kind, 1.0) }));
            Assert.That(views.TakeLog(), Is.EqualTo(i == 0 ? ["new 12 x1"] : Array.Empty<string>()));
            Assert.That(saves.Log.Count(x => x is nameof(IContext.SaveChangesAsync) or nameof(IContext.SavePairAtomicallyAsync)), Is.EqualTo(i == 0 ? 2 : 0), "Each reward is stored on its own.");
        }

        using var stored = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration);
        Assert.That(await stored.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false), Has.Exactly(1).Items);
        this.World.Logger.Errors.Clear();
    }

    private static string Describe(CastleSiegeGuild guild) => $"{guild.GuildName} {guild.Side} {guild.Score} {guild.IsAllianceMaster}";

    /// <summary>Logs the changes.</summary>
    [System.Runtime.InteropServices.Guid("93E7B5E1-5F1E-4C67-8C16-0F6B5A0B4D11")]
    private sealed class Changes : ICastleSiegeStateChangedPlugIn
    {
        /// <summary>Gets the changes.</summary>
        public List<string> Log { get; } = [];

        /// <inheritdoc />
        public ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState)
        {
            this.Log.Add($"{previousState} {context.State}");
            return default;
        }
    }
}
