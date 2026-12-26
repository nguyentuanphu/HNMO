// <copyright file="MapChangePlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;

/// <summary>Shows the map where the character is now.</summary>
/// <param name="player">The player who sees it.</param>
/// <remarks>Unconfirmed: after a failed change the client gets the current place, without having to load a map.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.MapChangePlugIn075_Name), Description = nameof(PlugInResources.MapChangePlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("88195844-06C7-4EDA-8501-8B75A8B4B3F4")]
public class MapChangePlugIn075(RemotePlayer player) : IMapChangePlugIn
{
    /// <inheritdoc />
    public ValueTask MapChangeAsync() => player.SendPlace075Async(true);

    /// <inheritdoc />
    public ValueTask MapChangeFailedAsync() => player.SendPlace075Async(false);
}
