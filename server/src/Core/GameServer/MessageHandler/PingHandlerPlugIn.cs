// <copyright file="PingHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles the regular report of the client with its time and its attack speed. A shorter packet is only a sign of life.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PingHandlerPlugIn_Name), Description = nameof(PlugInResources.PingHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5EC0FCA3-726B-45CA-A696-BB94FF7E7497")]
public class PingHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PingAction _action = new();

    /// <inheritdoc />
    public override byte Key => Ping.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < Ping.Length)
        {
            player.ReportAlive();
            return default;
        }

        Ping message = new(packet, false);
        return this._action.PingAsync(player, message.TickCount, message.AttackSpeed);
    }
}
