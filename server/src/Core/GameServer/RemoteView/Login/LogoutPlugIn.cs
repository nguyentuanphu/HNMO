// <copyright file="LogoutPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Login;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Tells the client where to go after a logout.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.LogoutPlugIn_Name), Description = nameof(PlugInResources.LogoutPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F4A5185B-B422-463D-8DF0-56F270A8831E")]
public class LogoutPlugIn(RemotePlayer player) : ILogoutPlugIn
{
    /// <inheritdoc />
    public ValueTask LogoutAsync(LogoutType logoutType) => player.Connection.SendLogoutResponseAsync((LogOutType)logoutType);
}
