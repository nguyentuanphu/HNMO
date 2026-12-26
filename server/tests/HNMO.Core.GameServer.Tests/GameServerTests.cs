// <copyright file="GameServerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Model = HNMO.Persistence.BasicModel;

/// <summary>The start and the end of a server.</summary>
[TestFixture]
internal class GameServerTests : GameServerTestBase
{
    /// <summary>What others see of a server.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DescriptionAsync()
    {
        List<string?> changes = [];
        this.Server.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        await this.Server.StartAsync().ConfigureAwait(false);
        var (player, _) = await this.ConnectAsync().ConfigureAwait(false);
        Assert.That((this.Server.CurrentConnections, changes.Count), Is.EqualTo((0, 2)), "who isn't logged in doesn't count");
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        var info = this.Server.CreateServerInfo();
        Assert.Multiple(() =>
        {
            Assert.That(info, Is.EqualTo(new ServerInfo(4, "Server 4", 1, 10)));
            Assert.That((this.Server.Id, ((IManageableServer)this.Server).Id, this.Server.Type, this.Server.Context.Id), Is.EqualTo(((byte)4, 4, ServerType.GameServer, (byte)4)));
            Assert.That(this.Server.ConfigurationId, Is.Not.EqualTo(Guid.Empty));
            Assert.That(changes, Is.EqualTo(new[] { "ServerState", "ServerState", "CurrentConnections" }));
        });
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That((this.Server.CurrentConnections, changes.Count), Is.EqualTo((0, 4)));
    }

    /// <summary>A server which already runs isn't started again, and one which stands isn't stopped.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartAndStopAsync()
    {
        await this.Server.ShutdownAsync().ConfigureAwait(false);
        await this.Server.StartAsync().ConfigureAwait(false);
        await ((IHostedService)this.Server).StartAsync(default).ConfigureAwait(false);
        await ((IHostedService)this.Server).StopAsync(default).ConfigureAwait(false);
        await this.Server.ShutdownAsync().ConfigureAwait(false);
        await this.Server.StartAsync().ConfigureAwait(false);
        Assert.That(this.Events, Is.EqualTo(new[] { "Starting", "start", "Started", "Stopping", "stop", "Stopped", "Starting", "start", "Started" }));
    }

    /// <summary>Without prices or without the default profile of items the server stays stopped.</summary>
    /// <param name="withoutPrices">Whether the prices are missing.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task UnusableConfigurationAsync(bool withoutPrices)
    {
        if (withoutPrices)
        {
            this.World.Configuration.ItemPriceDefinitions.Clear();
        }
        else
        {
            this.World.Configuration.ItemStatProfiles.Single().Name = "other";
        }

        await this.Server.StartAsync().ConfigureAwait(false);
        Assert.That((this.Server.ServerState, this.Events.Count), Is.EqualTo((ServerState.Stopped, 0)));
    }

    /// <summary>Items without a profile don't prevent the start.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemsWithoutProfileAsync()
    {
        var profile = this.World.Configuration.ItemStatProfiles.Single();
        var slot = new Model.ItemSlotType { Id = Guid.NewGuid() };
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Name = "Helmet", ItemSlot = slot });
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Name = "Armor", ItemSlot = slot, StatProfile = profile });
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Name = "Potion" });
        Assert.That(ResolvedItemStatProfile.GetWearableItemsWithoutProfile(this.World.Configuration).Select(x => $"{x.Name}"), Is.EqualTo(new[] { "Helmet" }));
        for (short i = 1; i < 11; i++)
        {
            this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Name = "Boots", ItemSlot = slot, Group = 11, Number = i });
        }

        await this.Server.StartAsync().ConfigureAwait(false);
        Assert.That(this.Server.ServerState, Is.EqualTo(ServerState.Started));
        var text = this.World.Logger.Messages.Single(x => x.Contains("no own profile", StringComparison.Ordinal));
        Assert.That(text, Does.StartWith("11 items").And.Contains("Helmet (0/0)").And.Contains("(11/9)").And.Not.Contains("(11/10)"));
    }

    /// <summary>There is no warning if every item which can be worn has a profile.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemsWithProfileAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Messages.Where(x => x.Contains("no own profile", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>Disposing a running server ends it like a shutdown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisposeAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        this.Events.Clear();
        await this.Server.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(this.Events, Is.EqualTo(new[] { "Stopping", "stop", "Stopped" }));
        Assert.That(await ((GameServerContext)this.Server.Context).GetOwnMapAsync(0).ConfigureAwait(false), Is.Null, "The game has ended.");
    }

    /// <summary>If a listener can't start, all are stopped, and the server can be started later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedStartAsync()
    {
        this.Server.AddListener(new FakeListener(this.Events) { Error = new InvalidOperationException("port") });
        this.Listener.StopError = new InvalidOperationException("stop");
        await this.Server.StartAsync().ConfigureAwait(false);
        Assert.That(this.Events, Is.EqualTo(new[] { "Starting", "start", "start", "stop", "stop", "Stopped" }));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Who connects gets the login window, and then can log in.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectingAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        var context = (GameServerContext)this.Server.Context;
        Assert.That((views.TakeLog(), player.PlayerState.CurrentState), Is.EqualTo((new[] { "login window" }, PlayerState.LoginScreen)));
        Assert.That((context.PlayerCount, context.WaitingForLoginCount, context.LoggedInPlayerCount), Is.EqualTo((1, 1, 0)));
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        Assert.That((context.WaitingForLoginCount, context.LoggedInPlayerCount, context.HumanLoggedInPlayerCount), Is.EqualTo((0, 1, 1)));
        player.Account = new Model.Account { Id = Guid.NewGuid(), IsBot = true };
        Assert.That((context.LoggedInPlayerCount, context.HumanLoggedInPlayerCount, context.LoadIndicatorPlayerCount), Is.EqualTo((1, 0, 1)));
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That((context.PlayerCount, context.WaitingForLoginCount, context.LoggedInPlayerCount), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>The settings of the bots say whether they count for the server list. They never take a place at the login.</summary>
    /// <param name="counts">Whether they count.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BotsAsync(bool counts)
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = new() { IncludeBotsInLoadIndicators = counts } });
        await this.Server.StartAsync().ConfigureAwait(false);
        var context = (GameServerContext)this.Server.Context;
        for (var i = 0; i < 12; i++)
        {
            var (bot, _) = await this.ConnectAsync().ConfigureAwait(false);
            bot.Account = new Model.Account { Id = Guid.NewGuid(), IsBot = i > 0 };
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        }

        Assert.That((this.Server.CurrentConnections, context.HumanLoggedInPlayerCount), Is.EqualTo((counts ? 12 : 1, 1)));

        // Ten players may be here, and there is one.
        Assert.That(Enumerable.Range(0, 11).Count(_ => context.TryReserveLoginPlace()), Is.EqualTo(9));
        context.ReleaseLoginPlace();
        Assert.That((context.TryReserveLoginPlace(), context.TryReserveLoginPlace()), Is.EqualTo((true, false)));
    }

    /// <summary>Nobody comes in while the server doesn't run.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectingToStoppedServerAsync()
    {
        var hasLeft = false;
        var views = new ServerViews();
        var player = new Player(this.Server.Context, views);
        player.PlayerDisconnected += _ =>
        {
            hasLeft = true;
            return default;
        };
        await this.Listener.ConnectAsync(player).ConfigureAwait(false);
        Assert.That((views.TakeLog().Length, hasLeft, ((GameServerContext)this.Server.Context).PlayerCount), Is.EqualTo((0, true, 0)));
    }

    /// <summary>A client which has gone before the server takes it in doesn't stay in the game.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GoneBeforeAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var views = new ServerViews();
        var player = new Player(this.Server.Context, views);
        await player.DisconnectAsync().ConfigureAwait(false);
        await this.Listener.ConnectAsync(player).ConfigureAwait(false);
        Assert.That((views.TakeLog().Length, ((GameServerContext)this.Server.Context).PlayerCount), Is.EqualTo((0, 0)));
    }

    /// <summary>At the end the players leave and are saved, but not before the listeners have stopped, and nothing is periodic any more.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShutdownAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var players = new[] { await this.JoinAsync("A").ConfigureAwait(false), await this.JoinAsync("B").ConfigureAwait(false) };
        foreach (var (player, _) in players)
        {
            player.PlayerDisconnected += x =>
            {
                lock (this.Events)
                {
                    this.Events.Add("left");
                }

                return default;
            };
        }

        this.Events.Clear();
        await this.Server.ShutdownAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(this.Events, Is.EqualTo(new[] { "Stopping", "stop", "left", "left", "Stopped" }));
        Assert.That(this.Servers.TakeLog().Count(x => x.StartsWith("PlayerLeftGameAsync 4", StringComparison.Ordinal)), Is.EqualTo(2));
    }

    /// <summary>A player of another server who is on a map of this one goes to the safe zone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuestAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var map = await ((GameServerContext)this.Server.Context).GetOwnMapAsync(0).ConfigureAwait(false);
        var home = await this.Context.GetOwnMapAsync(0).ConfigureAwait(false);
        this.AddSpawnGate(home!.Definition);
        var guest = await this.EnterAsync("Guest").ConfigureAwait(false);
        await guest.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(guest.CurrentMap, Is.SameAs(home));
        await home.RemoveAsync(guest).ConfigureAwait(false);
        await map!.AddAsync(guest).ConfigureAwait(false);
        guest.PlayerDisconnected += _ =>
        {
            this.Events.Add("left");
            return default;
        };
        await this.Server.ShutdownAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((this.Events[^1], this.Events.Contains("left"), guest.PlayerState.CurrentState.IsDisconnectedOrFinished()), Is.EqualTo(("Stopped", false, false)));
        Assert.That((guest.Position.X, guest.Position.Y), Is.EqualTo((77, 78)));
        Assert.That(this.World.Logger.Messages.Where(IsStaying), Is.Empty);
    }

    /// <summary>If there is no safe zone for a guest, that's written into the log.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuestWithoutSafezoneAsync()
    {
        await this.Server.StartAsync().ConfigureAwait(false);
        var map = await ((GameServerContext)this.Server.Context).GetOwnMapAsync(0).ConfigureAwait(false);
        var guest = await this.EnterAsync("Guest").ConfigureAwait(false);
        await guest.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await guest.CurrentMap!.RemoveAsync(guest).ConfigureAwait(false);
        await map!.AddAsync(guest).ConfigureAwait(false);
        await this.Server.ShutdownAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(this.World.Logger.Messages.Where(IsStaying).ToList(), Has.Count.EqualTo(1));
    }

    /// <summary>The arguments of the events.</summary>
    [Test]
    public void EventArguments()
    {
        var request = new RequestPlayerIdEventArgs();
        Assert.That((request.Cancel, request.PlayerId), Is.EqualTo((true, (ushort)0)));
        request.PlayerId = 5;
        Assert.That(request.PlayerId, Is.EqualTo(5));
    }

    private static bool IsStaying(string text) => text.StartsWith("Player Guest of another server stays", StringComparison.Ordinal);

    private void AddSpawnGate(DataModel.Configuration.GameMapDefinition map)
        => map.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = map, IsSpawnGate = true, X1 = 77, X2 = 77, Y1 = 78, Y2 = 78 });
}
