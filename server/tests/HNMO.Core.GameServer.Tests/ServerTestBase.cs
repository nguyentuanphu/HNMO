// <copyright file="ServerTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Makes the running game of a server for each test.</summary>
internal abstract class ServerTestBase : GameContextTestBase
{
    protected OtherServers Servers { get; private set; } = null!;

    protected GameServerContext Context => (GameServerContext)this.Game;

    /// <summary>Replaces the usual game by the one of a server.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpServerAsync()
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Servers = OtherServers.Create();
        this.World.Configuration.Maps.Add(this.World.FirstMap.Definition);
        this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        this.Game = this.CreateContext(this.CreateDefinition(3));
    }

    protected GameServerDefinition CreateDefinition(byte id)
    {
        var settings = new Model.GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 10 };
        foreach (var map in this.World.Configuration.Maps)
        {
            settings.Maps.Add(map);
        }

        return new Model.GameServerDefinition
        {
            Id = Guid.NewGuid(), ServerID = id, Description = $"Server {id}", ExperienceRate = 1, GameConfiguration = this.World.Configuration, ServerConfiguration = settings,
        };
    }

    protected GameServerContext CreateContext(GameServerDefinition definition, IMapHostLocator? locator = null)
        => new(
            definition,
            this.Servers.Guilds,
            this.Servers.Events,
            this.Servers.Logins,
            this.Servers.Friends,
            this.World.PersistenceContextProvider,
            null,
            this.World,
            this.World.PlugInManager,
            mapHostLocator: locator,
            clock: this.World.Clock);
}
