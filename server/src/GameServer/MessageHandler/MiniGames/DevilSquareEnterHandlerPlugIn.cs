// <copyright file="DevilSquareEnterHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.Runtime.InteropServices;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for devil square enter request packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DevilSquareEnterHandlerPlugIn_Name), Description = nameof(PlugInResources.DevilSquareEnterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("550FFF1B-E31C-44BA-8CC9-100D5649CC87")]
internal class DevilSquareEnterHandlerPlugIn : IPacketHandlerPlugIn
{
    /// <summary>
    /// The game action which contains the logic to enter the mini game.
    /// </summary>
    private readonly EnterMiniGameAction _enterAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => DevilSquareEnterRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < DevilSquareEnterRequest.Length
            || player.SelectedCharacter?.CharacterClass is null)
        {
            return;
        }

        DevilSquareEnterRequest request = packet;
        var actualLevel = request.SquareLevel + 1;
        byte ticketIndex = 0xFF;
        if (request.TicketItemInventoryIndex != 0xFF)
        {
            var adjusted = request.TicketItemInventoryIndex - InventoryConstants.EquippableSlotsCount;
            if (adjusted < 0)
            {
                return;
            }

            ticketIndex = (byte)adjusted;
        }

        await this._enterAction.TryEnterMiniGameAsync(player, MiniGameType.DevilSquare, actualLevel, ticketIndex).ConfigureAwait(false);
    }
}