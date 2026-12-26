// <copyright file="DevilSquareEnterHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;

/// <summary>Asks for entering the devil square. The client counts the levels from 0. The slot of the ticket is counted from the first one of the bag.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DevilSquareEnterHandlerPlugIn_Name), Description = nameof(PlugInResources.DevilSquareEnterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("550FFF1B-E31C-44BA-8CC9-100D5649CC87")]
public class DevilSquareEnterHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly EnterMiniGameAction _action = new();

    /// <inheritdoc />
    public override byte Key => DevilSquareEnterRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => DevilSquareEnterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        DevilSquareEnterRequest message = packet;
        return player.SelectedCharacter?.CharacterClass is null
            ? default
            : this._action.TryEnterMiniGameAsync(player, MiniGameType.DevilSquare, message.SquareLevel + 1, (byte)(message.TicketItemInventoryIndex - InventoryConstants.EquippableSlotsCount));
    }
}
