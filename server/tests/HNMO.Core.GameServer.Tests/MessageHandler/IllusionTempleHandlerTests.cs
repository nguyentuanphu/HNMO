// <copyright file="IllusionTempleHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Tests.World;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.MiniGames;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets of the Illusion Temple with a temple which really runs.</summary>
[TestFixture]
internal class IllusionTempleHandlerTests : MiniGameRunTestBase
{
    private readonly IllusionTempleSkillRequestHandlerPlugIn _skill = new();
    private readonly IllusionTempleRewardRequestHandlerPlugIn _reward = new();

    /// <summary>The skill 210 costs five points. A packet which is too short does nothing.</summary>
    [TestCase(9, 5)]
    [TestCase(8, 10)]
    public async Task UseSkillAsync(int length, int expected)
    {
        var (player, game) = await this.BeginTempleAsync().ConfigureAwait(false);
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilAsync(() => game.IsBattleRunning).ConfigureAwait(false);
        await this._skill.HandlePacketAsync(player, Packet(0x02, 210, 0)[..length]).ConfigureAwait(false);
        Assert.That(game.GetSkillPoints(player), Is.EqualTo(expected));
    }

    /// <summary>The target comes from the packet.</summary>
    [Test]
    public async Task TargetAsync()
    {
        var (player, game) = await this.BeginTempleAsync().ConfigureAwait(false);
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilAsync(() => game.IsBattleRunning).ConfigureAwait(false);
        var other = game.Players.Single(x => x != player);
        await other.MoveAsync(player.Position).ConfigureAwait(false);
        await this._skill.HandlePacketAsync(player, Packet(0x02, 213, (ushort)(other.Id + 500))).ConfigureAwait(false);
        Assert.That(game.GetSkillPoints(player), Is.EqualTo(10));
        await this._skill.HandlePacketAsync(player, Packet(0x02, 213, other.Id)).ConfigureAwait(false);
        Assert.That(game.GetSkillPoints(player), Is.EqualTo(5));
    }

    /// <summary>After the end the player goes away with its reward.</summary>
    [TestCase(4, true)]
    [TestCase(3, false)]
    public async Task ClaimRewardAsync(int length, bool isGone)
    {
        this.World.SecondMap.Definition.Number = 2;
        this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        var (player, game) = await this.BeginTempleAsync().ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        await this._reward.HandlePacketAsync(player, Packet(0x05, 0, 0)[..length]).ConfigureAwait(false);
        Assert.That(player.CurrentMiniGame is null, Is.EqualTo(isGone));
    }

    /// <summary>Elsewhere both do nothing.</summary>
    [Test]
    public async Task ElsewhereAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var place = (player.CurrentMap, player.Position);
        await this._skill.HandlePacketAsync(player, Packet(0x02, 210, 0)).ConfigureAwait(false);
        await this._reward.HandlePacketAsync(player, Packet(0x05, 0, 0)).ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.Position), Is.EqualTo(place));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    private static Memory<byte> Packet(byte code, ushort skill, ushort target)
    {
        var result = new byte[] { 0xC1, 9, 0xBF, code, 0, 0, 0, 0, 0 };
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4), skill);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(6), target);
        return result;
    }

    private async Task<(Player Player, IllusionTempleGame Game)> BeginTempleAsync()
    {
        this.World.Configuration.Monsters.Add(Npc(IllusionTempleGame.StatueNumber));
        var definition = this.Define(MiniGameType.IllusionTemple, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var (player, _, game) = await this.JoinAsync(definition, "One").ConfigureAwait(false);
        await this.JoinAsync(definition, "Two").ConfigureAwait(false);

        // The preparation of 20 seconds comes on top.
        await this.BeginAsync(game, 1_220_000).ConfigureAwait(false);
        return (player, (IllusionTempleGame)game);
    }
}
