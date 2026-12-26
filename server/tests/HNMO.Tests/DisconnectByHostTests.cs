// <copyright file="DisconnectByHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Pipelines;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests disconnecting a player or account by the host or a game master.
/// </summary>
[TestFixture]
public class DisconnectByHostTests
{
    /// <summary>
    /// Disconnecting by character name sends the bilingual <c>HnmoKickNotice</c> (using "chủ server") before
    /// disconnecting the remote player, so the client stops reconnecting and displays why.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectPlayerAsync_RemotePlayer_SendsBilingualKickNoticeBeforeDisconnectAsync()
    {
        using var server = CreateServer();
        var (player, output, connection) = await CreateRemotePlayerAsync(server, "host-kick", "Kicked").ConfigureAwait(false);
        byte[] bytesAtDisconnect = [];
        connection.Setup(c => c.DisconnectAsync())
            .Callback(() => bytesAtDisconnect = output.ToArray())
            .Returns(ValueTask.CompletedTask);

        var found = await server.DisconnectPlayerAsync("Kicked").ConfigureAwait(false);

        Assert.That(found, Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).Or.EqualTo(PlayerState.Disconnected));
        var noticeJson = ExtractKickNoticeJson(bytesAtDisconnect);
        Assert.That(noticeJson, Is.Not.Null, "HnmoKickNotice must be flushed before the connection disconnects.");
        using var doc = JsonDocument.Parse(noticeJson!);
        Assert.That(doc.RootElement.GetProperty("reasonEn").GetString(), Is.EqualTo("You were disconnected by the host."));
        Assert.That(doc.RootElement.GetProperty("reasonVi").GetString(), Is.EqualTo("Bạn đã bị chủ server ngắt kết nối."));
        Assert.That(doc.RootElement.GetProperty("reasonVi").GetString(), Does.Not.Contain("chủ máy chủ"));
        Assert.That(doc.RootElement.GetProperty("blockMinutes").GetInt32(), Is.Zero);
    }

    /// <summary>
    /// Disconnecting by account name sends the bilingual <c>HnmoKickNotice</c> with the formatted reason.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectAccountAsync_RemotePlayer_SendsBilingualKickNoticeWithReasonAsync()
    {
        using var server = CreateServer();
        var (_, output, _) = await CreateRemotePlayerAsync(server, "host-kick", "Kicked").ConfigureAwait(false);

        var found = await server.DisconnectAccountAsync("host-kick", "Rule violation", 0).ConfigureAwait(false);

        Assert.That(found, Is.True);
        var noticeJson = ExtractKickNoticeJson(output.ToArray());
        Assert.That(noticeJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(noticeJson!);
        Assert.That(doc.RootElement.GetProperty("reasonEn").GetString(), Is.EqualTo("You were disconnected by the host: Rule violation"));
        Assert.That(doc.RootElement.GetProperty("reasonVi").GetString(), Is.EqualTo("Bạn đã bị chủ server ngắt kết nối: Rule violation"));
        Assert.That(doc.RootElement.GetProperty("reasonVi").GetString(), Does.Not.Contain("chủ máy chủ"));
    }

    /// <summary>
    /// Disconnecting an active offline leveling/trade session by character name stops it via
    /// <see cref="GameLogic.Offline.OfflinePlayerManager.StopAsync"/> so it is unregistered and disposed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectPlayerAsync_ActiveOfflinePlayer_StopsViaOfflinePlayerManagerAsync()
    {
        using var server = CreateServer();
        var offlinePlayer = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(server.Context).ConfigureAwait(false);
        offlinePlayer.Account!.LoginName = "off-kick";
        offlinePlayer.SelectedCharacter!.Name = "OffKicked";
        Assert.That(server.Context.OfflinePlayerManager.TryAdd("off-kick", offlinePlayer), Is.True);
        ((GameContext)server.Context).PlayersByCharacterName["OffKicked"] = offlinePlayer;

        var found = await server.DisconnectPlayerAsync("OffKicked").ConfigureAwait(false);

        Assert.That(found, Is.True);
        Assert.That(server.Context.OfflinePlayerManager.IsActive("off-kick"), Is.False);
        Assert.That(offlinePlayer.IsDisposed, Is.True);
    }

    /// <summary>
    /// A failing notice never prevents <see cref="GameServer.DisconnectPlayerAsync"/> from disconnecting the player.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailingNoticeDoesNotPreventDisconnectAsync()
    {
        using var server = CreateServer();
        var player = await PlayerTestHelper.CreatePlayerAsync(server.Context).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Kicked";
        await server.Context.AddPlayerAsync(player).ConfigureAwait(false);
        ((GameContext)server.Context).PlayersByCharacterName["Kicked"] = player;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(p => p.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Throws(new InvalidOperationException("closed"));

        Assert.That(await server.DisconnectPlayerAsync("Kicked").ConfigureAwait(false), Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).Or.EqualTo(PlayerState.Disconnected));
    }

    private static async Task<(RemotePlayer Player, MemoryStream Output, Mock<IConnection> Connection)> CreateRemotePlayerAsync(
        GameServer server,
        string loginName,
        string characterName)
    {
        var output = new MemoryStream();
        var writer = PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true));
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new AsyncLock());
        connection.Setup(c => c.DisconnectAsync()).Returns(ValueTask.CompletedTask);

        var player = new RemotePlayer(server.Context, connection.Object, new ClientVersion(6, 3, ClientLanguage.English));
        var character = PlayerTestHelper.CreateCharacter(server.Context);
        character.Name = characterName;
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.Account!.LoginName = loginName;
        await server.Context.AddPlayerAsync(player).ConfigureAwait(false);
        ((GameContext)server.Context).PlayersByCharacterName[characterName] = player;
        return (player, output, connection);
    }

    private static string? ExtractKickNoticeJson(byte[] bytes)
    {
        var offset = 0;
        while (offset + 3 <= bytes.Length)
        {
            var header = bytes[offset];
            int length = header switch
            {
                0xC1 or 0xC3 => bytes[offset + 1],
                0xC2 or 0xC4 => (bytes[offset + 1] << 8) | bytes[offset + 2],
                _ => 0,
            };

            if (length <= 0 || offset + length > bytes.Length)
            {
                break;
            }

            if (header == HnmoKickNotice.HeaderType
                && length >= 5
                && bytes[offset + 3] == HnmoKickNotice.Code
                && bytes[offset + 4] == HnmoKickNotice.SubCode)
            {
                HnmoKickNotice notice = bytes.AsMemory(offset, length);
                return notice.Json;
            }

            offset += length;
        }

        return null;
    }

    private static GameServer CreateServer()
    {
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var serverConfiguration = new Mock<GameServerConfiguration>();
        serverConfiguration.SetupAllProperties();
        serverConfiguration.Setup(c => c.Maps).Returns(gameConfiguration.Maps);

        return new GameServer(
            new BasicModel.GameServerDefinition
            {
                ServerID = 1,
                GameConfiguration = gameConfiguration,
                ServerConfiguration = serverConfiguration.Object,
            },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new InMemoryPersistenceContextProvider(),
            new Mock<IFriendServer>().Object,
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            new ConfigurationChangeMediator());
    }
}
