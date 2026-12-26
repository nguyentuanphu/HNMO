// <copyright file="ChaosCastleEnterHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks for entering the chaos castle. The level of the character counts, and not the one which the client names.</summary>
/// <remarks>Unconfirmed: the slot of the ticket is taken as the client says it.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosCastleEnterHandlerPlugIn_Name), Description = nameof(PlugInResources.ChaosCastleEnterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D4F0076F-86D2-4712-B9FD-6B1C58B71969")]
public class ChaosCastleEnterHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly EnterMiniGameAction _action = new();

    /// <inheritdoc />
    public override byte Key => ChaosCastleEnterRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => ChaosCastleEnterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        ChaosCastleEnterRequest message = packet;
        if (packet.Span[3] != ChaosCastleEnterRequest.SubCode || player.SelectedCharacter?.CharacterClass is null)
        {
            return default;
        }

        var level = player.GetSuitableMiniGameDefinition(MiniGameType.ChaosCastle, message.CastleLevel)?.GameLevel ?? message.CastleLevel;
        return this._action.TryEnterMiniGameAsync(player, MiniGameType.ChaosCastle, level, message.TicketItemInventoryIndex);
    }
}
