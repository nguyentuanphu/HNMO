// <copyright file="CastleSiegeWeaponExplosionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>The client says that the shot of a machine has landed. The server knows that by itself, so nothing happens.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeWeaponExplosionHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeWeaponExplosionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("22FD0175-4E27-4286-9BED-2C08CE99FD2A")]
[BelongsToGroup(CastleSiegeMachineGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeWeaponExplosionHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => WeaponExplosionRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet) => default;
}
