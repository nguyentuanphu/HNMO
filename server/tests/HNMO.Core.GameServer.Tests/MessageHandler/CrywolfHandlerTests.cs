// <copyright file="CrywolfHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Crywolf;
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
    /// <param name="message">What the player is told.</param>
    /// <returns>The task.</returns>
    [TestCase(0, "There is no battle for Crywolf now.")]
    [TestCase(1, "The battle for Crywolf takes place on another server.")]
    public async Task StateAsync(byte serverId, string message)
    {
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
            var answers = await this.AskAsync("C1 BD 03 00 01", 0x0D).ConfigureAwait(false);
            Assert.That(answers.Select(x => System.Text.Encoding.UTF8.GetString(x)), Has.One.Contains(message));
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
