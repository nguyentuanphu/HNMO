// <copyright file="ShowLoginWindowPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Login;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Lets the client show its login, after it has connected.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowLoginWindowPlugIn_Name), Description = nameof(PlugInResources.ShowLoginWindowPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C5240952-1870-4F09-A3E4-9F6413845A23")]
public class ShowLoginWindowPlugIn(RemotePlayer player) : IShowLoginWindowPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLoginWindowAsync() => player.Connection.SendGameServerEnteredAsync(ViewExtensions.ConstantPlayerId, string.Empty, ClientVersionResolver.Resolve(player.ClientVersion));
}
