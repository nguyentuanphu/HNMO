// <copyright file="CastleSiegeCrownStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether the crown can be taken.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeCrownStatePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeCrownStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("50531428-FE54-458D-85D0-143DF1106D38")]
public class CastleSiegeCrownStatePlugIn(RemotePlayer player) : ICastleSiegeCrownStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCrownStateAsync(bool isAvailable)
        => player.Connection.SendCastleSiegeCrownStateUpdateAsync(isAvailable ? CastleSiegeCrownState.Accessible : CastleSiegeCrownState.Protected);
}
