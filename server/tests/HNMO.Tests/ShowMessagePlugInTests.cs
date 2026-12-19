// <copyright file="ShowMessagePlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;

/// <summary>
/// Tests for the <see cref="ShowMessagePlugIn"/>.
/// </summary>
[TestFixture]
public class ShowMessagePlugInTests
{
    private static readonly ClientVersion Season6 = new(6, 3, ClientLanguage.English);

    /// <summary>
    /// A slide notice is sent as <see cref="SlideNotice"/> packet: queued in the notice band,
    /// shown once, in white and at the default speed of the client.
    /// </summary>
    [Test]
    public async ValueTask SlideNoticeIsSentAsSlideNoticePacketAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer(Season6);

        await new ShowMessagePlugIn(player).ShowMessageAsync("Hola ñ", MessageType.SlideNotice).ConfigureAwait(false);

        var data = output.ToArray();
        var packet = new SlideNotice(data);
        Assert.Multiple(() =>
        {
            Assert.That(data, Has.Length.EqualTo(SlideNoticeRef.GetRequiredSize("Hola ñ")));
            Assert.That(packet.Header.Type, Is.EqualTo(SlideNotice.HeaderType));
            Assert.That(packet.Header.Code, Is.EqualTo(SlideNotice.Code));
            Assert.That(packet.Header.Length, Is.EqualTo(data.Length));
            Assert.That(packet.Type, Is.EqualTo(14));
            Assert.That(packet.LoopCount, Is.EqualTo(1));
            Assert.That(packet.LoopDelay, Is.EqualTo(0));
            Assert.That(packet.Color, Is.EqualTo(0xFFFFFFFF));
            Assert.That(packet.Speed, Is.EqualTo(0));
            Assert.That(packet.Message, Is.EqualTo("Hola ñ"));
            Assert.That(data[^1], Is.EqualTo(0), "The message has to be terminated.");
        });
    }

    /// <summary>
    /// Clients before season 1 get a slide notice as golden notice.
    /// </summary>
    [Test]
    public async ValueTask SlideNoticeFallsBackToGoldenNoticeForOldClientsAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer(new ClientVersion(0, 75, ClientLanguage.Invariant));

        await new ShowMessagePlugIn(player).ShowMessageAsync("Hi", MessageType.SlideNotice).ConfigureAwait(false);

        Assert.That(output.ToArray(), Is.EqualTo(new byte[] { 0xC1, 7, 0x0D, 0, (byte)'H', (byte)'i', 0 }));
    }

    /// <summary>
    /// Verifies server 0x0D wire framing across all four realms (s6, s9, arena with "000000000" / SlideNotice vs classic unpadded bytes[4..]).
    /// </summary>
    /// <param name="realm">The logical realm id.</param>
    /// <param name="season">The season number.</param>
    /// <param name="episode">The episode number.</param>
    [TestCase("s6", 6, 3)]
    [TestCase("s9", 9, 0)]
    [TestCase("arena", 9, 0)]
    [TestCase("classic", 0, 75)]
    public async ValueTask ShowMessage_Frames0x0DPacketCorrectlyAcrossAllRealmsAsync(string realm, byte season, byte episode)
    {
        var version = new ClientVersion(season, episode, ClientLanguage.English);
        foreach (var messageType in new[] { MessageType.BlueNormal, MessageType.GoldenCenter, MessageType.GuildNotice })
        {
            var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer(version);
            var text = $"Hi {realm}";
            await new ShowMessagePlugIn(player).ShowMessageAsync(text, messageType).ConfigureAwait(false);

            var data = output.ToArray();
            var packet = new ServerMessage(data);
            Assert.Multiple(() =>
            {
                Assert.That(packet.Header.Code, Is.EqualTo(0x0D), realm);
                var expectedPayload = season > 0 ? "000000000" + text : text;
                Assert.That(packet.Message, Is.EqualTo(expectedPayload), $"{realm} ({messageType})");
                Assert.That(data[3], Is.EqualTo((byte)messageType), $"{realm} ({messageType}) type byte");
            });
        }
    }
}
