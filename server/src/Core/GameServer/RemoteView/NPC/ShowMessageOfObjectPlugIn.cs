// <copyright file="ShowMessageOfObjectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.NPC;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows what somebody says over its head.</summary>
/// <param name="player">The player.</param>
/// <remarks>BUG-RV-08: A text of more than 249 bytes doesn't fit into the packet, and it's not divided.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMessageOfObjectPlugIn_Name), Description = nameof(PlugInResources.ShowMessageOfObjectPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("41D28CD1-1FB7-4AF7-B635-8AF9923351BD")]
public class ShowMessageOfObjectPlugIn(RemotePlayer player) : IShowMessageOfObjectPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMessageOfObjectAsync(string message, IIdentifiable sender) => player.Connection.SendObjectMessageAsync(sender.GetId(player), message);
}
