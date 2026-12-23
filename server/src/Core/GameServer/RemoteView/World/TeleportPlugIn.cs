// <copyright file="TeleportPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;

/// <summary>Shows the character at another place of the same map.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("9506F77B-CA72-4150-87E3-57C889C91F02")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class TeleportPlugIn(RemotePlayer player) : ITeleportPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTeleportedAsync() => player.SendPlaceAsync(false);
}
