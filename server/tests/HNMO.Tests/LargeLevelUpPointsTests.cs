// <copyright file="LargeLevelUpPointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;

/// <summary>
/// The messages about entering the world and a new level have 16 bits for the unspent level-up points. Above 65,535, one more
/// message with 32 bits follows them, so that the character window doesn't count down from a wrong number.
/// </summary>
[TestFixture]
public class LargeLevelUpPointsTests
{
    private static ClientVersion ExtendedClient { get; } = new(106, 3, ClientLanguage.Invariant);

    /// <summary>The extra message comes only when it is needed; the other message is as before for a client which doesn't know the new one.</summary>
    /// <param name="points">The unspent level-up points.</param>
    /// <param name="inOldMessage">What the messages with 16 bits say.</param>
    /// <param name="isExtraMessageExpected">If set to <c>true</c>, the message with 32 bits follows.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 0, false)]
    [TestCase(65535, 65535, false)]
    [TestCase(65536, 65535, true)]
    [TestCase(1234567, 65535, true)]
    [TestCase(int.MaxValue, 65535, true)]
    public async Task AllPointsReachTheClientAsync(int points, int inOldMessage, bool isExtraMessageExpected)
    {
        var (player, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(ExtendedClient, 0, false, character => character.LevelUpPoints = points).ConfigureAwait(false);
        await using var closing = player.ConfigureAwait(false);
        Check(0x03, packet => ((CharacterInformationExtended)packet.AsMemory()).LevelUpPoints);

        output.SetLength(0);
        await new UpdateLevelExtendedPlugIn(player).UpdateLevelAsync().ConfigureAwait(false);
        Check(0x05, packet => ((CharacterLevelUpdateExtended)packet.AsMemory()).LevelUpPoints);

        void Check(byte subCode, Func<byte[], ushort> read)
        {
            var packets = MapDiscriminatorRemoteViewTests.ReadPackets(output);
            var index = packets.FindIndex(packet => packet[2] == 0xF3 && packet[3] == subCode);
            Assert.That(index, Is.Not.Negative);
            Assert.That(read(packets[index]), Is.EqualTo(inOldMessage));
            var extra = packets.Where(packet => packet[2] == HnmoLevelUpPoints.Code && packet[3] == HnmoLevelUpPoints.SubCode).ToList();
            Assert.That(extra, Has.Count.EqualTo(isExtraMessageExpected ? 1 : 0));
            if (isExtraMessageExpected)
            {
                Assert.That(packets.IndexOf(extra[0]), Is.EqualTo(index + 1));
                Assert.That(((HnmoLevelUpPoints)extra[0].AsMemory()).LevelUpPoints, Is.EqualTo(points));
            }
        }
    }

    /// <summary>The clients of the older messages don't get a message they never had.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OlderClientsDoNotGetTheNewMessageAsync()
    {
        var (player, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(new ClientVersion(6, 3, ClientLanguage.English), 0, false, character => character.LevelUpPoints = 300000).ConfigureAwait(false);
        await using var closing = player.ConfigureAwait(false);
        await new UpdateLevelPlugIn(player).UpdateLevelAsync().ConfigureAwait(false);
        Assert.That(MapDiscriminatorRemoteViewTests.ReadPackets(output).Select(packet => packet[2]), Does.Contain(0xF3).And.Not.Contain(0xF5));
    }
}
