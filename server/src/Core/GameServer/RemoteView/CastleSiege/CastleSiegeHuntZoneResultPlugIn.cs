// <copyright file="CastleSiegeHuntZoneResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows results at the hunting zone.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeHuntZoneResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeHuntZoneResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ACD57B49-E816-45D9-8C70-39FB4EC0F2AF")]
public class CastleSiegeHuntZoneResultPlugIn(RemotePlayer player) : ICastleSiegeHuntZoneResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowEntranceSettingResultAsync(CastleSiegeRequestResult result, bool isPublic)
        => player.Connection.SendCastleSiegeHuntingZoneEntranceSettingResponseAsync((byte)result, isPublic);

    /// <inheritdoc />
    public ValueTask ShowEnterResultAsync(bool success) => player.Connection.SendCastleSiegeHuntingZoneEnterResponseAsync(success ? (byte)1 : (byte)0);
}
