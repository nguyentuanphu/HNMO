// <copyright file="ShowGuildCreationDialogPlugIn.cs" company="HNMO">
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
/// Shows the window in which a guild is founded.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildCreationDialogPlugIn_Name), Description = nameof(PlugInResources.ShowGuildCreationDialogPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ED6FBE5F-7A27-477D-B238-E6E77CF113D8")]
public class ShowGuildCreationDialogPlugIn(RemotePlayer player) : IShowGuildCreationDialogPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildCreationDialogAsync()
        => player.Connection.SendShowGuildCreationDialogAsync();
}
