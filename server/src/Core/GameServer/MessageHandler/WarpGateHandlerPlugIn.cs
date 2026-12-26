// <copyright file="WarpGateHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Lets a player go through a gate, or teleport with the skill of the wizards.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.WarpGateHandlerPlugIn_Name), Description = nameof(PlugInResources.WarpGateHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D8F56DA4-774B-42AF-96AC-12A10EA0187B")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class WarpGateHandlerPlugIn : WarpGateBaseHandlerPlugIn, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => EnterGateRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => EnterGateRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        EnterGateRequest message = packet;
        return this.EnterAsync(player, message.GateNumber, new(message.TeleportTargetX, message.TeleportTargetY));
    }
}
