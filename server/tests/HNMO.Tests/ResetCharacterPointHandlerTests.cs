// <copyright file="ResetCharacterPointHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit tests for <see cref="ResetCharacterPointHandlerPlugIn"/> (<c>0xF2 0x00</c>).
/// </summary>
[TestFixture]
public class ResetCharacterPointHandlerTests
{
    /// <summary>
    /// Verifies that <see cref="MainPacketHandlerPlugInContainer"/> resolves opcode <c>0xF2</c> to
    /// <see cref="ResetCharacterPointHandlerPlugIn"/>.
    /// </summary>
    [Test]
    public void MainContainerRoutesOpcodeF2ToResetCharacterPointHandler()
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugIn<IPacketHandlerPlugIn, ResetCharacterPointHandlerPlugIn>();
        var versionProvider = new Mock<IClientVersionProvider>();
        versionProvider.Setup(v => v.ClientVersion).Returns(new ClientVersion(6, 3, ClientLanguage.English));

        using var container = new MainPacketHandlerPlugInContainer(versionProvider.Object, manager, new NullLoggerFactory());
        container.Initialize();

        var handler = container[ResetCharacterPointRequest.Code];
        Assert.That(handler, Is.TypeOf<ResetCharacterPointHandlerPlugIn>());
    }

    /// <summary>
    /// Verifies that a valid <c>0xF2 0x00</c> packet with the <see cref="NpcWindow.StatReInitializer"/> NPC open and no
    /// equipped items resets stats to base values, refunds invested points, and closes the NPC dialog.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ValidRequestWithStatReInitializerAndNoEquippedItemsResetsStatsAsync()
    {
        var player = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 100).ConfigureAwait(false);
        var npc = await OpenStatReInitializerNpcAsync(player, NpcWindow.StatReInitializer).ConfigureAwait(false);
        var packet = (Memory<byte>)new ResetCharacterPointRequest(new byte[ResetCharacterPointRequest.Length]);

        await new ResetCharacterPointHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false);

        Assert.That(player.Attributes![Stats.BaseStrength], Is.EqualTo(28));
        Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(100));
        Assert.That(player.Money, Is.EqualTo(49_000));
        Assert.That(player.OpenedNpc, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Mock.Get(player.ViewPlugIns.GetPlugIn<INpcDialogClosedPlugIn>()!)
            .Verify(p => p.DialogClosedAsync(npc.Definition), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateCharacterBaseStatsPlugIn>()!)
            .Verify(p => p.UpdateCharacterBaseStatsAsync(), Times.Once);
    }

    /// <summary>
    /// Verifies that requests without the <see cref="NpcWindow.StatReInitializer"/> window open or with wrong subcodes are ignored.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RequestWithoutStatReInitializerOrWrongSubcodeDoesNothingAsync()
    {
        var player = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 80).ConfigureAwait(false);
        var packet = (Memory<byte>)new ResetCharacterPointRequest(new byte[ResetCharacterPointRequest.Length]);
        var handler = new ResetCharacterPointHandlerPlugIn();

        // Not in NPC dialog at all.
        await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        Assert.That(player.Attributes![Stats.BaseStrength], Is.EqualTo(108));

        // Wrong NPC window (Merchant).
        await OpenStatReInitializerNpcAsync(player, NpcWindow.Merchant).ConfigureAwait(false);
        await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(108));
        Assert.That(player.Money, Is.EqualTo(50_000));

        // Right NPC window, wrong subcode (0x01) or truncated packet.
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.OpenedNpc = null;
        await OpenStatReInitializerNpcAsync(player, NpcWindow.StatReInitializer).ConfigureAwait(false);
        var wrongSubcode = new byte[] { 0xC1, 0x04, 0xF2, 0x01 };
        await handler.HandlePacketAsync(player, wrongSubcode).ConfigureAwait(false);
        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x03, 0xF2 }).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(108));
        Assert.That(player.Money, Is.EqualTo(50_000));
    }

    /// <summary>
    /// Verifies that requests while items are equipped refuse the stat reset without charging zen or changing stats.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RequestWithEquippedItemsIsRefusedAsync()
    {
        var player = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 60).ConfigureAwait(false);
        await OpenStatReInitializerNpcAsync(player, NpcWindow.StatReInitializer).ConfigureAwait(false);
        var sword = player.PersistenceContext.CreateNew<Item>();
        sword.Definition = new Persistence.BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 2, Durability = 20 };
        sword.Durability = 20;
        Assert.That(await player.Inventory!.AddItemAsync(0, sword).ConfigureAwait(false), Is.True);
        var expectedMessage = player.GetLocalizedMessage(nameof(PlayerMessage.CantResetStatsWithEquippedItems));
        var packet = (Memory<byte>)new ResetCharacterPointRequest(new byte[ResetCharacterPointRequest.Length]);

        await new ResetCharacterPointHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false);

        Assert.That(player.Attributes![Stats.BaseStrength], Is.EqualTo(88));
        Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.Zero);
        Assert.That(player.Money, Is.EqualTo(50_000));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(expectedMessage, MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// Verifies that burst flooding <c>0xF2 0x00</c> is rate-limited per player.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FloodRequestsAreRateLimitedPerPlayerAsync()
    {
        var player = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 40).ConfigureAwait(false);
        await OpenStatReInitializerNpcAsync(player, NpcWindow.StatReInitializer).ConfigureAwait(false);
        var sword = player.PersistenceContext.CreateNew<Item>();
        sword.Definition = new Persistence.BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 2, Durability = 20 };
        sword.Durability = 20;
        await player.Inventory!.AddItemAsync(0, sword).ConfigureAwait(false);
        var packet = (Memory<byte>)new ResetCharacterPointRequest(new byte[ResetCharacterPointRequest.Length]);
        var handler = new ResetCharacterPointHandlerPlugIn();

        for (var i = 0; i < 20; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), MessageType.BlueNormal), Times.Exactly(8));
    }

    /// <summary>
    /// Verifies that stat reset with <see cref="StatResetConfiguration.MoveHome"/> enabled and
    /// <see cref="StatResetConfiguration.LogOut"/> disabled never leaves the player stuck in
    /// <see cref="PlayerState.NpcDialogOpened"/> even when moving home cannot warp.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ResetStatsWithMoveHomeAndNoLogoutDoesNotLeavePlayerInNpcDialogOpenedAsync()
    {
        // Case 1: MoveHome = true, LogOut = false, HomeMap missing/unconfigured (MoveHomeAsync does not warp).
        var player = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 50).ConfigureAwait(false);
        var config = player.GameContext.FeaturePlugIns.GetPlugIn<StatResetFeaturePlugIn>()!.Configuration!;
        config.MoveHome = true;
        config.LogOut = false;
        var npc = await OpenStatReInitializerNpcAsync(player, NpcWindow.StatReInitializer).ConfigureAwait(false);

        await new ResetStatsAction(player, npc).ResetStatsAsync().ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "player must not remain stuck in NpcDialogOpened when MoveHome cannot warp");
        Mock.Get(player.ViewPlugIns.GetPlugIn<INpcDialogClosedPlugIn>()!)
            .Verify(p => p.DialogClosedAsync(npc.Definition), Times.Once);

        // Case 2: MoveHome = true, LogOut = false, valid HomeMap spawn gate warps player cleanly and closes NPC dialog.
        var playerWithHome = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 50).ConfigureAwait(false);
        var homeConfig = playerWithHome.GameContext.FeaturePlugIns.GetPlugIn<StatResetFeaturePlugIn>()!.Configuration!;
        homeConfig.MoveHome = true;
        homeConfig.LogOut = false;
        var homeMapDef = playerWithHome.CurrentMap!.Definition;
        homeMapDef.ExitGates.Add(new Persistence.BasicModel.ExitGate
        {
            Map = homeMapDef,
            IsSpawnGate = true,
            X1 = 10,
            X2 = 10,
            Y1 = 10,
            Y2 = 10,
        });
        Mock.Get(playerWithHome.SelectedCharacter!.CharacterClass!).Setup(c => c.HomeMap).Returns(homeMapDef);
        var homeNpc = await OpenStatReInitializerNpcAsync(playerWithHome, NpcWindow.StatReInitializer).ConfigureAwait(false);

        await new ResetStatsAction(playerWithHome, homeNpc).ResetStatsAsync().ConfigureAwait(false);

        Assert.That(playerWithHome.OpenedNpc, Is.Null);
        Assert.That(playerWithHome.PlayerState.CurrentState, Is.Not.EqualTo(PlayerState.NpcDialogOpened));
        Mock.Get(playerWithHome.ViewPlugIns.GetPlugIn<INpcDialogClosedPlugIn>()!)
            .Verify(p => p.DialogClosedAsync(homeNpc.Definition), Times.Once);
    }

    /// <summary>
    /// Verifies that stat reset with <see cref="StatResetConfiguration.MoveHome"/> and
    /// <see cref="StatResetConfiguration.LogOut"/> both enabled clears <see cref="Player.OpenedNpc"/>
    /// and transitions to <see cref="PlayerState.Authenticated"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ResetStatsWithMoveHomeAndLogoutClearsOpenedNpcAndLogsOutAsync()
    {
        var player = await CreateStatResetPlayerAsync(money: 50_000, investedStrength: 50).ConfigureAwait(false);
        var config = player.GameContext.FeaturePlugIns.GetPlugIn<StatResetFeaturePlugIn>()!.Configuration!;
        config.MoveHome = true;
        config.LogOut = true;
        var npc = await OpenStatReInitializerNpcAsync(player, NpcWindow.StatReInitializer).ConfigureAwait(false);

        await new ResetStatsAction(player, npc).ResetStatsAsync().ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
        Mock.Get(player.ViewPlugIns.GetPlugIn<ILogoutPlugIn>()!)
            .Verify(p => p.LogoutAsync(LogoutType.BackToCharacterSelection), Times.Once);
    }

    private static async ValueTask<Player> CreateStatResetPlayerAsync(int money, int investedStrength)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var map = await player.GameContext.GetMapAsync(0).ConfigureAwait(false)
                  ?? throw new InvalidOperationException("Map 0 not initialized.");
        map.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Attributes![Stats.Level] = 100;
        player.Attributes[Stats.BaseStrength] += investedStrength;
        player.Money = money;
        var config = new StatResetConfiguration
        {
            RequiredLevel = 1,
            RequiredMoney = 1_000,
            MoveHome = false,
            LogOut = false,
        };
        player.GameContext.FeaturePlugIns.AddPlugIn(new StatResetFeaturePlugIn { Configuration = config }, true);
        return player;
    }

    private static async ValueTask<NonPlayerCharacter> OpenStatReInitializerNpcAsync(Player player, NpcWindow window)
    {
        var map = await player.GameContext.GetMapAsync(0).ConfigureAwait(false)
                  ?? throw new InvalidOperationException("Map 0 not initialized.");
        var npcDefinition = new Persistence.BasicModel.MonsterDefinition
        {
            Number = 250,
            ObjectKind = NpcObjectKind.PassiveNpc,
            NpcWindow = window,
            Designation = "Stat ReInitializer",
        };
        var spawnArea = new Persistence.BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = npcDefinition,
            GameMap = map.Definition,
            X1 = 125,
            X2 = 125,
            Y1 = 125,
            Y2 = 125,
            Quantity = 1,
        };
        var npc = new NonPlayerCharacter(spawnArea, npcDefinition, map);
        player.OpenedNpc = npc;
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
        return npc;
    }
}
