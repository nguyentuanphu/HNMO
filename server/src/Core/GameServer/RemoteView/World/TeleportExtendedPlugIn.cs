// <copyright file="TeleportExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;

/// <summary>Shows the character at another place of the same map.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("C7589970-B7A3-4C1C-83B0-40981697E794")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class TeleportExtendedPlugIn(RemotePlayer player) : ITeleportPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTeleportedAsync() => player.SendPlaceExtendedAsync(false);
}
