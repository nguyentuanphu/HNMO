// <copyright file="CastleSiegeCrownAccessStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using CastleSiegeCrownAccessState = HNMO.GameLogic.Views.CastleSiege.CastleSiegeCrownAccessState;

/// <summary>Shows how the attempt to take the crown goes.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeCrownAccessStatePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeCrownAccessStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9F13B1D3-70F6-47A1-AE2A-A3F1BCC35A6A")]
public class CastleSiegeCrownAccessStatePlugIn(RemotePlayer player) : ICastleSiegeCrownAccessStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCrownAccessStateAsync(CastleSiegeCrownAccessState state, TimeSpan accumulatedTime)
        => player.Connection.SendCastleSiegeCrownAccessStateAsync((CastleSiegeCrownAccessStateType)state, accumulatedTime.TotalMilliseconds.ToInteger());
}
