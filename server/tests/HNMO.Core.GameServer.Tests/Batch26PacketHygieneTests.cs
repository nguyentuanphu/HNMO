// <copyright file="Batch26PacketHygieneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.GameLogic.Tests.Players;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.GameServer.MessageHandler.MiniGames;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Verifies packet handlers return quietly on invalid client values without throwing.</summary>
[TestFixture]
internal sealed class Batch26PacketHygieneTests
{
    /// <summary>CharacterStatIncrease, MiniGameOpeningState, and SaveKeyConfiguration handlers ignore invalid values without throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvalidValuesReturnQuietlyWithoutThrowingAsync()
    {
        Assert.That(((CharacterStatAttribute)99).TryGetAttributeDefinition(out var def), Is.False);
        Assert.That(def, Is.Null);

        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var statFrame = new byte[IncreaseCharacterStatPoint.Length];
            statFrame[0] = 0xC1;
            statFrame[1] = (byte)statFrame.Length;
            statFrame[2] = IncreaseCharacterStatPoint.Code;
            statFrame[3] = IncreaseCharacterStatPoint.SubCode;
            statFrame[4] = 99;
            await new CharacterStatIncreasePacketHandlerPlugIn().HandlePacketAsync(player, statFrame).ConfigureAwait(false);

            var miniGameFrame = new byte[MiniGameOpeningStateRequest.Length];
            miniGameFrame[0] = 0xC1;
            miniGameFrame[1] = (byte)miniGameFrame.Length;
            miniGameFrame[2] = MiniGameOpeningStateRequest.Code;
            miniGameFrame[3] = 200;
            await new MiniGameOpeningStateRequestHandlerPlugIn().HandlePacketAsync(player, miniGameFrame).ConfigureAwait(false);

            var shortKeyFrame = new byte[] { 0xC1, 0x03, SaveKeyConfiguration.Code };
            await new CharacterKeyConfigurationPacketHandlerPlugIn().HandlePacketAsync(player, shortKeyFrame).ConfigureAwait(false);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }
}
