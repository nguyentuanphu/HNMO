// <copyright file="ShowGuildMasterDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the question whether the player wants to lead a guild.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildMasterDialogPlugIn_Name), Description = nameof(PlugInResources.ShowGuildMasterDialogPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("77D430E0-8BED-425B-8BB5-7BBAFA9BFBFF")]
public class ShowGuildMasterDialogPlugIn(RemotePlayer player) : IShowGuildMasterDialogPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildMasterDialogAsync()
        => player.Connection.SendShowGuildMasterDialogAsync();
}
