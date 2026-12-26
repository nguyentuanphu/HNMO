// <copyright file="CastleSiegeHuntZoneGuardInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the dialog of the guard of the hunting zone.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeHuntZoneGuardInfoPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeHuntZoneGuardInfoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("66A19818-AE03-4812-B870-1D80AF8C4F1A")]
public class CastleSiegeHuntZoneGuardInfoPlugIn(RemotePlayer player) : ICastleSiegeHuntZoneGuardInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowHuntZoneGuardInfoAsync(CastleSiegeHuntZoneAccessType accessType, bool isPublic, int currentPrice, int maximumPrice, int priceStep)
        => player.Connection.SendCastleSiegeHuntingZoneGuardInfoAsync((byte)accessType, isPublic, currentPrice.ToInteger(), maximumPrice.ToInteger(), priceStep.ToInteger());
}
