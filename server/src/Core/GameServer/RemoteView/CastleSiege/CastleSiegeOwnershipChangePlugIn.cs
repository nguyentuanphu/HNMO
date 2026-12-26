// <copyright file="CastleSiegeOwnershipChangePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows which guild has taken the castle.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeOwnershipChangePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeOwnershipChangePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("11A4F0AF-7EA7-4534-8470-50EEF31BF464")]
public class CastleSiegeOwnershipChangePlugIn(RemotePlayer player) : ICastleSiegeOwnershipChangePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowOwnershipChangeAsync(string guildName)
        => player.Connection.SendCastleSiegeBattleProcessAsync(CastleSiegeBattleProcessState.CrownRegistrationSucceeded, guildName);
}
