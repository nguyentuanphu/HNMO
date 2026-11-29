// <copyright file="KanturuGatewayTalkRangeTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using Moq;
using HNMO.Pathfinding;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Tests for the range rule of the Kanturu gateway machine: it can only be used from 5.5 cells (straight line)
/// on the same map; every other NPC keeps its own rules.
/// </summary>
[TestFixture]
public class KanturuGatewayTalkRangeTest
{
    private const short GatewayNumber = 367;
    private const short OtherNpcNumber = 240;
    private const byte NpcX = 141;
    private const byte NpcY = 191;

    /// <summary>
    /// Tests the offsets around the limit: inside, outside, exactly 5.5 cells and just above it.
    /// </summary>
    /// <param name="dx">The horizontal offset.</param>
    /// <param name="dy">The vertical offset.</param>
    /// <param name="expected">Whether the offset is in range.</param>
    [TestCase(0, 0, true)]
    [TestCase(5, 2, true)]
    [TestCase(-2, -5, true)]
    [TestCase(5, 0, true)]
    [TestCase(4, 4, false)]
    [TestCase(5, 3, false)]
    [TestCase(6, 0, false)]
    [TestCase(5.5, 0, true)]
    [TestCase(0, -5.5, true)]
    [TestCase(5.5, 0.01, false)]
    public void OffsetIsInRangeOnlyWithinFivePointFiveCells(double dx, double dy, bool expected)
    {
        Assert.That(KanturuGatewayPlugIn.IsWithinTalkRange(dx, dy), Is.EqualTo(expected));
    }

    /// <summary>
    /// Tests that the squared limit is 30.25 (5.5 cells).
    /// </summary>
    [Test]
    public void LimitIsFivePointFiveCellsSquared()
    {
        Assert.That(KanturuGatewayPlugIn.TalkRangeSquared, Is.EqualTo(30.25));
    }

    /// <summary>
    /// Tests the player and NPC positions on the same map.
    /// </summary>
    /// <param name="playerX">The player's x.</param>
    /// <param name="playerY">The player's y.</param>
    /// <param name="expected">Whether the player is in range.</param>
    [TestCase(141, 186, true)]
    [TestCase(139, 186, true)]
    [TestCase(143, 186, true)]
    [TestCase(138, 186, false)]
    [TestCase(141, 185, false)]
    [TestCase(146, 189, true)]
    [TestCase(145, 187, false)]
    public async ValueTask PlayerPositionOnTheSameMapAsync(int playerX, int playerY, bool expected)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point((byte)playerX, (byte)playerY);

        Assert.That(KanturuGatewayPlugIn.IsWithinTalkRange(player, CreateNpc(player, GatewayNumber)), Is.EqualTo(expected));
    }

    /// <summary>
    /// Tests that a machine of another map (or instance) is never in range, however close the cells are.
    /// </summary>
    [Test]
    public async ValueTask OtherMapInstanceIsNeverInRangeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Position = new Point(NpcX, NpcY);
        var otherInstance = new GameMap(player.CurrentMap!.Definition, TimeSpan.FromSeconds(1), 8);
        var npc = new Mock<NonPlayerCharacter>(new MonsterSpawnArea(), new MonsterDefinition { Number = GatewayNumber }, otherInstance);
        npc.SetupGet(n => n.Position).Returns(new Point(NpcX, NpcY));

        Assert.That(KanturuGatewayPlugIn.IsWithinTalkRange(player, npc.Object), Is.False);
    }

    /// <summary>
    /// Tests that talking to the gateway machine from inside the range opens its dialog (the player keeps it as its NPC).
    /// </summary>
    [Test]
    public async ValueTask TalkingFromInsideTheRangeOpensTheDialogAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        RegisterGateway(player);
        var npc = CreateNpc(player, GatewayNumber);
        player.Position = new Point(NpcX - 2, NpcY - 5);

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.SameAs(npc));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
    }

    /// <summary>
    /// Tests that talking to the gateway machine from outside the range does nothing at all.
    /// </summary>
    [Test]
    public async ValueTask TalkingFromOutsideTheRangeIsRefusedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        RegisterGateway(player);
        var npc = CreateNpc(player, GatewayNumber);
        player.Position = new Point(NpcX - 4, NpcY - 4);

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// Tests that other NPCs are not affected by the gateway rule: they open from any distance as before.
    /// </summary>
    [Test]
    public async ValueTask OtherNpcsKeepTheirRulesAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        RegisterGateway(player);
        var npc = CreateNpc(player, OtherNpcNumber);
        player.Position = new Point(NpcX - 50, NpcY - 50);

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.SameAs(npc));
    }

    /// <summary>
    /// Tests that an open gateway dialog is closed on the server when the player has left the range, and kept while inside it.
    /// </summary>
    [Test]
    public async ValueTask OpenDialogIsClosedWhenThePlayerLeavesTheRangeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        RegisterGateway(player);
        var npc = CreateNpc(player, GatewayNumber);
        player.Position = new Point(NpcX, NpcY - 5);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        Assert.That(player.OpenedNpc, Is.SameAs(npc));

        Assert.That(await KanturuGatewayPlugIn.EnsureInTalkRangeAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(player.OpenedNpc, Is.SameAs(npc));

        player.Position = new Point(NpcX, NpcY - 8);

        Assert.That(await KanturuGatewayPlugIn.EnsureInTalkRangeAsync(player).ConfigureAwait(false), Is.False);
        Assert.That(player.OpenedNpc, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// Tests that without an open gateway dialog the range check refuses (the 0xD1 requests need the dialog).
    /// </summary>
    [Test]
    public async ValueTask NoDialogMeansNoEntryAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        RegisterGateway(player);
        player.Position = new Point(NpcX, NpcY - 3);

        Assert.That(await KanturuGatewayPlugIn.EnsureInTalkRangeAsync(player).ConfigureAwait(false), Is.False);
    }

    private static void RegisterGateway(Player player)
    {
        // The mocked configuration of the helper has no mini game list; the dialog reads it for the entrance state.
        if (player.GameContext.Configuration.MiniGameDefinitions is null)
        {
            Mock.Get(player.GameContext.Configuration).SetupGet(c => c.MiniGameDefinitions).Returns(new List<MiniGameDefinition>());
        }

        var plugIn = new KanturuGatewayPlugIn
        {
            Configuration = new NpcTalkPlugInConfiguration { Npc = new MonsterDefinition { Number = GatewayNumber } },
        };
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(plugIn);
    }

    private static NonPlayerCharacter CreateNpc(Player player, short number)
    {
        var definition = new Mock<MonsterDefinition> { CallBase = true };
        definition.Object.Number = number;
        definition.SetupGet(d => d.ItemCraftings).Returns(new List<HNMO.DataModel.Configuration.ItemCrafting.ItemCrafting>());
        var npc = new Mock<NonPlayerCharacter>(new MonsterSpawnArea(), definition.Object, player.CurrentMap!);
        npc.SetupGet(n => n.Position).Returns(new Point(NpcX, NpcY));
        return npc.Object;
    }
}
