// <copyright file="ShowLoginResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Login;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Login;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether a login worked.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("9BA2646B-72C2-4876-A316-C9AADB386037")]
public class ShowLoginResultPlugIn(RemotePlayer player) : IShowLoginResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLoginResultAsync(LoginResult loginResult) => player.Connection.SendLoginResponseAsync((LoginResponse.LoginResult)loginResult);
}
