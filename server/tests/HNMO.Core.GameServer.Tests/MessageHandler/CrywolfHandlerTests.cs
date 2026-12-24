// <copyright file="CrywolfHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the packets about the fight for Crywolf.</summary>
[TestFixture]
internal class CrywolfHandlerTests : HandlerTestBase
{
    /// <summary>Without the event only the question for the chances has an answer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutEventAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 BD 00").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 BD 03 00 01").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.SendAsync("C1 BD 09").ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 05 BD 09 00") }));
    }

    /// <summary>The state, the chances, and that the other servers only follow. A packet which is too short does nothing.</summary>
    /// <param name="serverId">The number of the server.</param>
    /// <returns>The task.</returns>
    [TestCase(0)]
    [TestCase(1)]
    public async Task StateAsync(byte serverId)
    {
        var map = (Model.GameMapDefinition)this.World.FirstMap.Definition;
        map.MonsterSpawns.Add(new Model.MonsterSpawnArea
        {
            Id = Guid.NewGuid(), GameMap = map, MonsterDefinition = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 205, ObjectKind = NpcObjectKind.PassiveNpc }, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1, SpawnTrigger = SpawnTrigger.Automatic,
        });
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CrywolfData), false, this.World.Configuration))
        {
            context.CreateNew<CrywolfData>().LastBattleEnd = this.World.Clock.UtcNow;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var game = new ServerGame(this.World, serverId);
        await using (game.ConfigureAwait(false))
        {
            await this.Player.DisposeAsync().ConfigureAwait(false);
            this.Connection = new();
            this.Player = new(game, this.Connection, SeasonSix, this.World.Random) { Account = this.Account };
            Assert.That(game.TryAddPlayer(this.Player), Is.True);
            await this.EnterAsync(SeasonSix).ConfigureAwait(false);
            await new CrywolfPlugIn().ExecuteTaskAsync(game).ConfigureAwait(false);
            Assert.That(await this.AskAsync("C1 BD 00").ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 06 BD 00 00 00") }));
            Assert.That(await this.AskAsync("C1 BD 09").ConfigureAwait(false), Is.EqualTo(new[] { Hex("C1 05 BD 09 05") }));
            Assert.That(await this.AskAsync("C1 BD 03 00", 0x0D).ConfigureAwait(false), Is.Empty);

            // Who isn't an altar has no answer at all.
            Assert.That(await this.SendAsync("C1 BD 03 00 01").ConfigureAwait(false), Has.None.Matches<byte[]>(x => x[2] is 0xBD or 0x0D));
            var altar = this.Player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == 205).Id;
            var answers = await this.SendAsync($"C1 BD 03 {altar >> 8:X2} {altar & 0xFF:X2}").ConfigureAwait(false);
            Assert.That(answers.Where(x => x[2] == 0x0D).Select(x => System.Text.Encoding.UTF8.GetString(x)), Has.One.Contains("There is no battle for Crywolf now."));
            Assert.That(answers.Where(x => x[2] == 0xBD).Select(Convert.ToHexString), Is.EqualTo(new[] { "C108BD030002013D" }));
        }
    }

    /// <summary>Sends a packet. The other packets, for example about the recovery, don't belong to it.</summary>
    private async Task<List<byte[]>> AskAsync(string packet, byte code = 0xBD) => [.. (await this.SendAsync(packet).ConfigureAwait(false)).Where(x => x[2] == code)];

    private sealed class ServerGame(PlayerWorld world, byte id) : GameContext(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock), IGameServerContext
    {
        public byte Id => id;

        public IGuildServer GuildServer => world.GuildServer;

        public ILoginServer LoginServer => ((IGameServerContext)world).LoginServer;

        public IFriendServer FriendServer => ((IGameServerContext)world).FriendServer;

        public IEventPublisher EventPublisher => world.EventPublisher;

        public GameServerConfiguration ServerConfiguration => ((IGameServerContext)world).ServerConfiguration;

        public bool AreGuildsRival(uint guildId, uint otherGuildId) => false;
    }
}
