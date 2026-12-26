// <copyright file="MiniGameOpeningStateRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks when a mini game opens.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MiniGameOpeningStateRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.MiniGameOpeningStateRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("15BAE3E6-4654-425A-8809-FA53A4C54D09")]
public class MiniGameOpeningStateRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly MiniGameOpeningStateRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => MiniGameOpeningStateRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => MiniGameOpeningStateRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        MiniGameOpeningStateRequest message = packet;
        if (player.SelectedCharacter?.CharacterClass is null)
        {
            return default;
        }

        var type = message.EventType switch
        {
            Network.Packets.MiniGameType.DevilSquare => MiniGameType.DevilSquare,
            Network.Packets.MiniGameType.BloodCastle => MiniGameType.BloodCastle,
            Network.Packets.MiniGameType.ChaosCastle => MiniGameType.ChaosCastle,
            Network.Packets.MiniGameType.CursedTemple or Network.Packets.MiniGameType.IllusionTemple => MiniGameType.IllusionTemple,
            Network.Packets.MiniGameType.Doppelganger => MiniGameType.Doppelganger,
            _ => throw new ArgumentOutOfRangeException(nameof(packet), message.EventType, "There is no such mini game."),
        };
        return this._action.HandleRequestAsync(player, type, message.EventLevel);
    }
}
