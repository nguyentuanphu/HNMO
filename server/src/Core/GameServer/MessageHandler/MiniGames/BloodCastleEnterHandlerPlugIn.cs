// <copyright file="BloodCastleEnterHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;

/// <summary>Asks for entering the blood castle.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BloodCastleEnterHandlerPlugIn_Name), Description = nameof(PlugInResources.BloodCastleEnterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("999D6CC6-7B5C-4D0A-89E5-DFC1A1E482FA")]
public class BloodCastleEnterHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly EnterMiniGameAction _action = new();

    /// <inheritdoc />
    public override byte Key => BloodCastleEnterRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => BloodCastleEnterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        BloodCastleEnterRequest message = packet;
        return player.SelectedCharacter?.CharacterClass is null
            ? default
            : this._action.TryEnterMiniGameAsync(player, MiniGameType.BloodCastle, message.CastleLevel, message.TicketItemInventoryIndex);
    }
}
