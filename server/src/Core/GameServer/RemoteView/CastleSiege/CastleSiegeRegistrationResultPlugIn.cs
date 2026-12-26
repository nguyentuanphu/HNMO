// <copyright file="CastleSiegeRegistrationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether a guild takes part, or not any more.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeRegistrationResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeRegistrationResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1FF48BAE-9F33-4316-B4C0-D6082653C383")]
public class CastleSiegeRegistrationResultPlugIn(RemotePlayer player) : ICastleSiegeRegistrationResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRegistrationResultAsync(CastleSiegeRegistrationResult result, string guildName)
        => player.Connection.SendCastleSiegeRegistrationResponseAsync((byte)result, guildName);

    /// <inheritdoc />
    public ValueTask ShowUnregistrationResultAsync(CastleSiegeUnregistrationResult result, bool isGivingUp, string guildName)
        => player.Connection.SendCastleSiegeUnregisterResponseAsync((byte)result, isGivingUp, guildName);
}
