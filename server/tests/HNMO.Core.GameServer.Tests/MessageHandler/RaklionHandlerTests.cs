// <copyright file="RaklionHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the packet which asks how far the event in Raklion is.</summary>
[TestFixture]
internal class RaklionHandlerTests : HandlerTestBase
{
    /// <summary>Without the event there is no answer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutEventAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 D1 10").ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The state, the state of Selupan, whether the hatchery is open, and the time until the next state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StateAsync()
    {
        var hatchery = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 58, TerrainData = new byte[3 + (256 * 256)], ExpMultiplier = 1 };
        var egg = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 460, ObjectKind = NpcObjectKind.Monster };
        egg.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = GameLogic.Attributes.Stats.MaximumHealth, Value = 10 });
        hatchery.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = hatchery, MonsterDefinition = egg, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60, Quantity = 1, WaveNumber = 1, SpawnTrigger = SpawnTrigger.OnceAtWaveStart });
        hatchery.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = hatchery, MonsterDefinition = egg, X1 = 70, X2 = 70, Y1 = 60, Y2 = 60, Quantity = 1, WaveNumber = 2, SpawnTrigger = SpawnTrigger.OnceAtWaveStart });
        this.World.Configuration.Maps.Add(hatchery);
        var game = new ServerGame(this.World);
        await using (game.ConfigureAwait(false))
        {
            await this.Player.DisposeAsync().ConfigureAwait(false);
            this.Connection = new();
            this.Player = new(game, this.Connection, SeasonSix, this.World.Random) { Account = this.Account };
            Assert.That(game.TryAddPlayer(this.Player), Is.True);
            await this.EnterAsync(SeasonSix).ConfigureAwait(false);
            var map = await game.GetMapAsync(hatchery).ConfigureAwait(false);
            var plugIn = new RaklionPlugIn();
            await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);
            Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 0C D1 10 00 00 01 00 00 00 00 00") }));
            await ((IAttackable)map!.GetObjects().Single()).TakeHitAsync(new HitResult(new HitInfo(100, 0, 0)), this.Player).ConfigureAwait(false);
            Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 0C D1 10 02 00 01 00 05 00 00 00") }));
        }
    }

    /// <summary>Asks for the state. The other packets, for example about the recovery, don't belong to it.</summary>
    private async Task<List<byte[]>> AskAsync() => [.. (await this.SendAsync("C1 D1 10").ConfigureAwait(false)).Where(x => x[2] == 0xD1 && x[3] == 0x10)];

    private sealed class ServerGame(PlayerWorld world) : GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock), IGameServerContext
    {
        public byte Id => 0;

        public IGuildServer GuildServer => world.GuildServer;

        public ILoginServer LoginServer => ((IGameServerContext)world).LoginServer;

        public IFriendServer FriendServer => ((IGameServerContext)world).FriendServer;

        public IEventPublisher EventPublisher => world.EventPublisher;

        public GameServerConfiguration ServerConfiguration => ((IGameServerContext)world).ServerConfiguration;

        public bool AreGuildsRival(uint guildId, uint otherGuildId) => false;
    }
}
