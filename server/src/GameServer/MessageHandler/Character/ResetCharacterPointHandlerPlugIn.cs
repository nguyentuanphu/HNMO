// <copyright file="ResetCharacterPointHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for character stat reinitialization requests (0xF2, 0x00 identifier)
/// triggered from the <see cref="NpcWindow.StatReInitializer"/> NPC dialog.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameServer.Properties.PlugInResources.ResetCharacterPointHandlerPlugIn_Name), Description = nameof(HNMO.GameServer.Properties.PlugInResources.ResetCharacterPointHandlerPlugIn_Description), ResourceType = typeof(HNMO.GameServer.Properties.PlugInResources))]
[Guid("9F3A7B12-4C81-4E5D-9A20-6B1D8C4E5F02")]
internal class ResetCharacterPointHandlerPlugIn : IPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 8, perSecond: 3.0);

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => ResetCharacterPointRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!RateLimiter.TryTake(player))
        {
            return;
        }

        if (packet.Length < ResetCharacterPointRequest.Length)
        {
            return;
        }

        ResetCharacterPointRequest request = packet;
        if (request.Header.SubCode != ResetCharacterPointRequest.SubCode)
        {
            return;
        }

        if (player.PlayerState.CurrentState != PlayerState.NpcDialogOpened
            || player.OpenedNpc?.Definition?.NpcWindow != NpcWindow.StatReInitializer)
        {
            return;
        }

        if (player.Inventory?.EquippedItems.Any() is true)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CantResetStatsWithEquippedItems)).ConfigureAwait(false);
            return;
        }

        await new ResetStatsAction(player, player.OpenedNpc).ResetStatsAsync().ConfigureAwait(false);
    }
}
