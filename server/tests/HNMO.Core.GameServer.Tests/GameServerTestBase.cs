// <copyright file="GameServerTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.Network.Analyzer.Archive;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A whole server with a listener without a network.</summary>
internal abstract class GameServerTestBase : ServerTestBase
{
    /// <summary>Gets the server.</summary>
    protected GameServer Server { get; private set; } = null!;

    /// <summary>Gets the listener.</summary>
    protected FakeListener Listener { get; private set; } = null!;

    /// <summary>Gets what happened to the listener and the state of the server.</summary>
    protected List<string> Events { get; } = [];

    /// <summary>Makes the server, with a configuration with which it can start.</summary>
    [SetUp]
    public void SetUpWholeServer()
    {
        this.Events.Clear();
        this.World.Configuration.ItemPriceDefinitions.Add(new Model.ItemPriceDefinition { Id = Guid.NewGuid() });
        this.World.Configuration.ItemStatProfiles.Add(new Model.ItemStatProfile { Id = Guid.NewGuid(), Name = ItemStatProfile.DefaultName });
        this.Server = this.CreateServer(this.CreateDefinition(4));
        this.Listener = new(this.Events);
        this.Server.AddListener(this.Listener);
        this.Server.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GameServer.ServerState))
            {
                this.Events.Add($"{this.Server.ServerState}");
            }
        };
    }

    /// <summary>Ends the server.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownServerAsync() => await this.Server.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);

    /// <summary>Makes a server.</summary>
    /// <param name="definition">Its stored settings.</param>
    /// <returns>The server.</returns>
    protected GameServer CreateServer(GameServerDefinition definition, IPacketArchive? archive = null) => new(
        definition,
        this.Servers.Guilds,
        this.Servers.Events,
        this.Servers.Logins,
        this.World.PersistenceContextProvider,
        this.Servers.Friends,
        this.World,
        this.World.PlugInManager,
        clock: this.World.Clock,
        packetArchive: archive);

    /// <summary>Waits for something.</summary>
    /// <param name="condition">What has to happen.</param>
    /// <returns>The task.</returns>
    protected static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }

    /// <summary>Lets a client connect.</summary>
    /// <returns>The player and what it sees.</returns>
    protected async Task<(Player Player, ServerViews Views)> ConnectAsync()
    {
        var views = new ServerViews();
        var player = new Player(this.Server.Context, views);
        await this.Listener.ConnectAsync(player).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        return (player, views);
    }

    /// <summary>Lets a client connect and come into the world.</summary>
    /// <param name="name">The name of the character.</param>
    /// <param name="loginName">The login name.</param>
    /// <param name="language">The code of the language of the account.</param>
    /// <returns>The player and what it sees.</returns>
    protected async Task<(Player Player, ServerViews Views)> JoinAsync(string name, string loginName = "login", string language = "en")
    {
        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = loginName, LanguageIsoCode = language };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var character = this.World.Character();
        character.Name = name;
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        views.TakeLog();
        return (player, views);
    }

    /// <summary>Waits until a client has got something.</summary>
    /// <param name="views">What it sees.</param>
    /// <param name="lines">The expected lines.</param>
    /// <returns>The task.</returns>
    protected static async Task ExpectAsync(ServerViews views, params string[] lines)
    {
        List<string> log = [];
        for (var i = 0; i < 100 && log.Count < lines.Length; i++)
        {
            log.AddRange(views.TakeLog());
            await Task.Delay(10).ConfigureAwait(false);
        }

        await Task.Delay(20).ConfigureAwait(false);
        log.AddRange(views.TakeLog());
        Assert.That(log, Is.EqualTo(lines));
    }
}
