// <copyright file="ChatCommandFaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using Moq;

/// <summary>
/// Regression tests for silent or crashing chat command edge cases found during live testing.
/// </summary>
[TestFixture]
public class ChatCommandFaultsTests
{
    /// <summary>
    /// <c>/world</c> without a message explains usage instead of returning silently.
    /// </summary>
    [Test]
    public async ValueTask WorldWithoutMessageShowsUsageAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new WorldChatChatCommandPlugIn().HandleCommandAsync(player, "/world").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("/world")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// <c>/move</c> to an unknown map tells the player instead of returning silently.
    /// </summary>
    [Test]
    public async ValueTask MoveToUnknownMapShowsMessageAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await new MoveChatCommandPlugIn().HandleCommandAsync(player, "/move nonexistentmap99").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("nonexistentmap99")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// <c>/add</c> without arguments reports missing arguments, and <c>/add str 5</c> with 0 points tells why.
    /// </summary>
    [Test]
    public async ValueTask AddMissingArgumentsAndInsufficientPointsShowMessagesAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.LevelUpPoints = 0;
        var cmd = new AddStatChatCommandPlugIn();

        await cmd.HandleCommandAsync(player, "/add").ConfigureAwait(false);
        await cmd.HandleCommandAsync(player, "/add str 5").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.IsAny<string>(), MessageType.BlueNormal), Times.Exactly(2));
    }

    /// <summary>
    /// <c>/partypass</c> tells the player when PartyOptionsPlugIn is disabled instead of returning silently.
    /// </summary>
    [Test]
    public async ValueTask PartyPassWhenDisabledShowsMessageAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("vi-VN");
        await new PartyPassChatCommandPlugIn().HandleCommandAsync(player, "/partypass").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Mật khẩu nhóm")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>
    /// <c>/createmonster</c> on a map without walkable spawn points catches the exception and tells the GM.
    /// </summary>
    [Test]
    public async ValueTask CreateMonsterWithoutWalkableSpawnPointShowsMessageAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext([]);
        gameContext.Configuration.Monsters.Add(new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 0, Designation = "Bull Fighter" });
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        for (var x = 0; x < 256; x++)
        {
            for (var y = 0; y < 256; y++)
            {
                player.CurrentMap!.Terrain.WalkMap[x, y] = false;
            }
        }

        await new CreateMonsterChatCommand().HandleCommandAsync(player, "/createmonster 0 0").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("spawn point", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal), Times.Once);
    }
}
