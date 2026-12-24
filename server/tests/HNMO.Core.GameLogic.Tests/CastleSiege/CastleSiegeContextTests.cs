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
        await this.RegisterAsync((weak.Id, 5), (late.Id, 5), (even.Id, 5), (strong.Id, 9), (ally.Id, 99), (lazy.Id, 0), (Guid.NewGuid(), 50)).ConfigureAwait(false);
        Assert.That(this.Siege.Guilds, Is.Empty);

        await this.GoToAsync(DayOfWeek.Friday, "00:00").ConfigureAwait(false);
        string[] expected = ["Owner Defense 0 True", "Ally Defense 0 False", "Strong Attack1 165 True", "Friend Attack1 165 False", "Late Attack2 145 True", "Even Attack3 145 True"];
        Assert.That(this.Siege.Guilds.Select(Describe), Is.EqualTo(expected));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).Guilds.Select(Describe), Is.EquivalentTo(expected));
        await this.GoToAsync(DayOfWeek.Saturday, "18:00").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:00").ConfigureAwait(false);
        Assert.That((this.Siege.IsEventRunning, ((HNMO.GameLogic.MiniGames.IEventStateProvider)this.Siege).IsSpawnWaveActive(0), this.Siege.Guilds.Count), Is.EqualTo((true, false, 6)));

        Assert.That(await this.Siege.ChangeOwnerAsync(CastleSiegeJoinSide.Attack2).ConfigureAwait(false), Is.True);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).OwnerGuildId, Is.EqualTo(late.Id));
        Assert.That(this.Siege.OwnerGuildId, Is.EqualTo(late.Id));
        await this.GoToAsync(DayOfWeek.Saturday, "22:04").ConfigureAwait(false);
        Assert.That((this.Siege.IsEventRunning, this.Siege.Guilds.Count), Is.EqualTo((false, 6)));
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds, Is.Empty);
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Is.Empty);
        using var stored = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeGuild), false, this.World.Configuration);
        Assert.That(await stored.GetAsync<CastleSiegeGuild>().ConfigureAwait(false), Is.Empty);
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

    /// <summary>A server which doesn't decide sees new data after exactly ten seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReadAgainAsync()
    {
        this.Settings.NpcDefinitions.Clear();
        var guild = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Thursday, "12:00:00").ConfigureAwait(false);
        await this.ReplaceGameAsync(1).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Thursday, "13:00:00").ConfigureAwait(false);
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId) = (true, guild.Id)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Thursday, "13:00:09").ConfigureAwait(false);
        Assert.That(this.Siege.OwnerGuildId, Is.Null);
        await this.GoToAsync(DayOfWeek.Thursday, "13:00:10").ConfigureAwait(false);
        Assert.That(this.Siege.OwnerGuildId, Is.EqualTo(guild.Id));
    }

    /// <summary>The settings can lower the number of attackers, but not raise it over three. One mark is enough, but none isn't.</summary>
    /// <param name="maximum">The number in the settings.</param>
    /// <param name="expected">The guilds which attack.</param>
    /// <returns>The task.</returns>
    [TestCase(1, "Three")]
    [TestCase(3, "Three Two One")]
    [TestCase(9, "Three Two One")]
    public async Task AttackersAsync(int maximum, string expected)
    {
        this.Settings.MaxAttackingGuilds = maximum;
        List<(Guid, int)> guilds = [];
        foreach (var (name, members, marks) in new[] { ("None", 90, 0), ("One", 22, 1), ("Late", 20, 1), ("Two", 20, 2), ("Three", 20, 3) })
        {
            guilds.Add(((await this.AddGuildAsync(name, members).ConfigureAwait(false)).Id, marks));
        }

        await this.RegisterAsync([.. guilds]).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Friday, "12:00").ConfigureAwait(false);
        Assert.That(string.Join(' ', this.Siege.Guilds.Select(x => x.GuildName)), Is.EqualTo(expected));
    }

    /// <summary>Everybody learns that the taxes of a new owner begin with nothing. If nobody attacks on the side, nothing happens.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CaptureAsync()
    {
        var (owner, enemy) = (await this.AddGuildAsync("Owner").ConfigureAwait(false), await this.AddGuildAsync("Enemy").ConfigureAwait(false));
        await this.StoreAsync((data, _) => (data.IsOccupied, data.OwnerGuildId, data.TaxStore, data.TaxChaos) = (true, owner.Id, 3, 2)).ConfigureAwait(false);
        await this.RegisterAsync((enemy.Id, 5)).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "20:30").ConfigureAwait(false);
        var (_, views) = await this.ComeAsync("Buyer").ConfigureAwait(false);
        Assert.That(await this.Siege.ChangeOwnerAsync(CastleSiegeJoinSide.Attack3).ConfigureAwait(false), Is.False);
        Assert.That((views.TakeLog().Length, this.Siege.OwnerGuildId), Is.EqualTo((0, (Guid?)owner.Id)));
        Assert.That(await this.Siege.ChangeOwnerAsync(CastleSiegeJoinSide.Attack1).ConfigureAwait(false), Is.True);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "new tax ChaosMachine 0", "new tax Store 0" }));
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

        ValueTask SendAsync(int index, byte team = 6, CastleSiegeCommandType command = CastleSiegeCommandType.Defend) => this.Siege.SendCommandAsync(players[index].Player, team, 10, 20, command);
        string[] GetReceivers() => [.. players.Where(x => x.Views.TakeLog().Contains("siege command 6 10 20 Defend")).Select(x => x.Player.Name)];
    }

    /// <summary>A reward comes with the entry into the world. One which nobody knows any more is removed. The realm doesn't matter.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendingRewardAsync()
    {
        await this.ReplaceGameAsync(0, RealmKind.Classic).ConfigureAwait(false);
        var (player, _) = await this.ComeAsync("Winner").ConfigureAwait(false);
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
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

        var plugIn = new CastleSiegePendingRewardPlugIn();
        await plugIn.PlayerStateChangedAsync(player, PlayerState.NpcDialogOpened, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Is.Empty);
        for (var i = 0; i < 2; i++)
        {
            await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
            Assert.That(player.Inventory.Items.Select(x => x.Definition), Is.EqualTo(new[] { kind }));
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
