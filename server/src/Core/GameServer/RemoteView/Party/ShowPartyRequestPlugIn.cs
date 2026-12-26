// <copyright file="ShowPartyRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Party;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Party;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Asks the player whether it wants to join a party.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowPartyRequestPlugIn_Name), Description = nameof(PlugInResources.ShowPartyRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D25E8B80-3128-4102-8916-98F3D68AA065")]
public class ShowPartyRequestPlugIn(RemotePlayer player) : IShowPartyRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowPartyRequestAsync(IPartyMember requester) => player.Connection.SendPartyRequestAsync(requester.Id);
}
