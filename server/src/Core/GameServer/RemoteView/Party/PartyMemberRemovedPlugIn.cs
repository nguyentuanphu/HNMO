// <copyright file="PartyMemberRemovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Party;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Party;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that a member left the party.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyMemberRemovedPlugIn_Name), Description = nameof(PlugInResources.PartyMemberRemovedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D69B37B3-9E7F-40D1-9260-BA7A4F6369A2")]
public class PartyMemberRemovedPlugIn(RemotePlayer player) : IPartyMemberRemovedPlugIn
{
    /// <inheritdoc />
    public ValueTask PartyMemberRemovedAsync(byte index) => player.Connection.SendRemovePartyMemberAsync(index);
}
