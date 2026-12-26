// <copyright file="CastleSiegeRegisteredGuildListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the guilds which want to take part in the siege.</summary>
/// <remarks>Guilds which have given up aren't in the list, so nobody is marked as such.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeRegisteredGuildListPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeRegisteredGuildListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7634BFFD-F6BF-400A-952F-81986A8B8A94")]
public class CastleSiegeRegisteredGuildListPlugIn(RemotePlayer player) : ICastleSiegeRegisteredGuildListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRegisteredGuildListAsync(IReadOnlyCollection<CastleSiegeGuildRegistration> registrations)
        => player.Connection.SendPacketAsync(CastleSiegeRegisteredGuildListRef.GetRequiredSize(registrations.Count), data =>
        {
            var packet = new CastleSiegeRegisteredGuildListRef(data) { Result = 1, GuildCount = (uint)registrations.Count };
            var i = 0;
            foreach (var registration in registrations)
            {
                var entry = packet[i++];
                entry.GuildName = registration.GuildName;
                entry.GuildMarkCount = registration.Marks.ToInteger();
                entry.SequenceNumber = (byte)Math.Clamp(registration.RegistrationOrder, byte.MinValue, byte.MaxValue);
            }
        });
}
