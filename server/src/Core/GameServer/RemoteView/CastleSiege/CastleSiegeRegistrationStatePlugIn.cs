// <copyright file="CastleSiegeRegistrationStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how the own guild is registered.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeRegistrationStatePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeRegistrationStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1CE1AF15-92BB-4022-BC71-189C125F4531")]
public class CastleSiegeRegistrationStatePlugIn(RemotePlayer player) : ICastleSiegeRegistrationStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRegistrationStateAsync(CastleSiegeRegistrationStateResult result, string guildName, int marks, bool isGivingUp, byte registrationRank)
        => player.Connection.SendCastleSiegeRegistrationStateResponseAsync((byte)result, guildName, marks.ToInteger(), isGivingUp, registrationRank);
}
