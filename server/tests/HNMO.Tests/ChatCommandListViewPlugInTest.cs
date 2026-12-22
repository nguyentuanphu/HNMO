// <copyright file="ChatCommandListViewPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Pipelines;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Persistence;
using HNMO.PlugIns;
using Nito.AsyncEx;
using CharacterStatus = HNMO.DataModel.Entities.CharacterStatus;

/// <summary>
/// Tests for sending the available chat commands to the client.
/// </summary>
[TestFixture]
public class ChatCommandListViewPlugInTest
{
    /// <summary>
    /// Tests that a description which is longer than the description field doesn't break the packet.
    /// </summary>
    [Test]
    public async Task LongDescriptionIsShortenedToFitThePacketAsync()
    {
        var (player, output) = CreateRemotePlayer();
        var view = new ChatCommandListViewPlugIn(player);
        var command = new ChatCommandInfo(
            "/test",
            "Test",
            new string('d', 300),
            CharacterStatus.GameMaster,
            "/test",
            []);

        await view.ShowChatCommandListAsync([command]).ConfigureAwait(false);

        var packet = new AvailableChatCommandRef(output.ToArray());
        Assert.That(Encoding.UTF8.GetByteCount(packet.Description), Is.EqualTo(256));
        Assert.That(packet.Description, Is.EqualTo(new string('d', 256)));
    }

    /// <summary>
    /// Tests that all textual fields of a command are shortened to the sizes of their packet fields.
    /// </summary>
    [Test]
    public async Task AllTextFieldsAreShortenedToFitThePacketAsync()
    {
        var (player, output) = CreateRemotePlayer();
        var view = new ChatCommandListViewPlugIn(player);
        var parameter = new ChatCommandParameterInfo(
            new string('p', 40),
            new string('s', 30),
            "String",
            true,
            [new string('v', 60)],
            ValueReferenceGroupWith: new string('g', 40));
        var command = new ChatCommandInfo(
            "/" + new string('c', 40),
            new string('n', 60),
            new string('d', 300),
            CharacterStatus.GameMaster,
            "usage",
            [parameter]);

        await view.ShowChatCommandListAsync([command]).ConfigureAwait(false);

        var packet = new AvailableChatCommandRef(output.ToArray());
        Assert.That(packet.Command, Is.EqualTo("/" + new string('c', 31)));
        Assert.That(packet.Name, Is.EqualTo(new string('n', 48)));
        Assert.That(packet.Description, Is.EqualTo(new string('d', 256)));
        Assert.That(packet[0].Name, Is.EqualTo(new string('p', 32)));
        Assert.That(packet[0].ShortName, Is.EqualTo(new string('s', 20)));
        Assert.That(packet[0].ValidValues, Is.EqualTo(new string('v', 48)));
        Assert.That(packet[0].ValueReferenceGroupWith, Is.EqualTo(new string('g', 32)));
    }

    /// <summary>
    /// Tests that shortening keeps whole characters instead of splitting a multi-byte character or surrogate pair.
    /// </summary>
    [Test]
    public void FitIntoFieldKeepsWholeCharacters()
    {
        var thirtyOne = new string('a', 31);

        Assert.That(ChatCommandListViewPlugIn.FitIntoField("Lorencia", 32), Is.EqualTo("Lorencia"));
        Assert.That(ChatCommandListViewPlugIn.FitIntoField(new string('a', 32), 32), Is.EqualTo(new string('a', 32)));
        Assert.That(ChatCommandListViewPlugIn.FitIntoField(thirtyOne + "é", 32), Is.EqualTo(thirtyOne), "'é' takes two bytes, which don't fit anymore");
        Assert.That(ChatCommandListViewPlugIn.FitIntoField(new string('洛', 11), 32), Is.EqualTo(new string('洛', 10)), "each takes three bytes");
        Assert.That(ChatCommandListViewPlugIn.FitIntoField("😀😀", 5), Is.EqualTo("😀"), "a surrogate pair must not be split");
    }

    private static (RemotePlayer Player, MemoryStream Output) CreateRemotePlayer()
    {
        var output = new MemoryStream();
        var connection = new Mock<IConnection>();
        connection.Setup(c => c.Output).Returns(PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true)));
        connection.Setup(c => c.OutputLock).Returns(new AsyncLock());
        connection.Setup(c => c.Connected).Returns(true);
        var gameContext = new Mock<IGameServerContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(new Mock<IPersistenceContextProvider>().Object);
        gameContext.Setup(c => c.Configuration).Returns(new GameConfiguration());
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        gameContext.Setup(c => c.LoggerFactory).Returns(new NullLoggerFactory());
        return (new RemotePlayer(gameContext.Object, connection.Object, default), output);
    }
}
