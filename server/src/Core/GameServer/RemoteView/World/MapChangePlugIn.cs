// <copyright file="MapChangePlugIn.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.MapChangePlugIn_Name), Description = nameof(PlugInResources.MapChangePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("234B477D-6FE9-4CAA-A03F-78CB25518B39")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class MapChangePlugIn(RemotePlayer player) : IMapChangePlugIn
{
    /// <inheritdoc />
    public ValueTask MapChangeAsync() => player.SendPlaceAsync(true);

    /// <inheritdoc />
    public ValueTask MapChangeFailedAsync() => player.SendPlaceAsync(false);
}
