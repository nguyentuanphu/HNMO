// <copyright file="WarpGateHandler075PlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Lets a player go through a gate with an old client, or teleport with the skill of the wizards.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.WarpGateHandler075PlugIn_Name), Description = nameof(PlugInResources.WarpGateHandler075PlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("264CFC8C-30D1-4536-97FD-6811A9544997")]
public class WarpGateHandler075PlugIn : WarpGateBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => EnterGateRequest075.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => EnterGateRequest075.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        EnterGateRequest075 message = packet;
        return this.EnterAsync(player, message.GateNumber, new(message.TeleportTargetX, message.TeleportTargetY));
    }
}
