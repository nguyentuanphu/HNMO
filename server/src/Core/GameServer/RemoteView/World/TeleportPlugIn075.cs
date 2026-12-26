// <copyright file="TeleportPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;

/// <summary>Shows the character at another place of the same map.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.TeleportPlugIn075_Name), Description = nameof(PlugInResources.TeleportPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("490DB5E5-9DB6-4068-9708-E7D69F82BF3B")]
public class TeleportPlugIn075(RemotePlayer player) : ITeleportPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTeleportedAsync() => player.SendPlace075Async(false);
}
