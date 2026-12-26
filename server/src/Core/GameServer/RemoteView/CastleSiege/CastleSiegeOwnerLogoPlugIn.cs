// <copyright file="CastleSiegeOwnerLogoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the logo of the guild which owns the castle.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeOwnerLogoPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeOwnerLogoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("27ECC1A2-56DC-4509-8AB4-A92CBE8F9999")]
public class CastleSiegeOwnerLogoPlugIn(RemotePlayer player) : ICastleSiegeOwnerLogoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowOwnerLogoAsync(ReadOnlyMemory<byte> logo)
        => player.Connection.SendCastleSiegeOwnerLogoAsync(logo);
}
