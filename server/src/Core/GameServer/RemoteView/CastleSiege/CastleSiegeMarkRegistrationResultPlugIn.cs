// <copyright file="CastleSiegeMarkRegistrationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether a mark of a guild was counted.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMarkRegistrationResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMarkRegistrationResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("12ED701D-B865-4D2B-B044-445E662BFE0E")]
public class CastleSiegeMarkRegistrationResultPlugIn(RemotePlayer player) : ICastleSiegeMarkRegistrationResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult result, string guildName, int marks)
        => player.Connection.SendCastleSiegeMarkRegistrationResponseAsync((byte)result, guildName, marks.ToInteger());
}
