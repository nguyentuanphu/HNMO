// <copyright file="MapChangeExtendedPlugIn.cs" company="HNMO">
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
/// <remarks>After a failed change the client gets the place without having to load a map. This view never shows a message, although the specification names one.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.MapChangeExtendedPlugIn_Name), Description = nameof(PlugInResources.MapChangeExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4ECDF254-172C-4222-B66F-0DDCB1F731E8")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class MapChangeExtendedPlugIn(RemotePlayer player) : IMapChangePlugIn
{
    /// <inheritdoc />
    public ValueTask MapChangeAsync() => player.SendPlaceExtendedAsync(true);

    /// <inheritdoc />
    public ValueTask MapChangeFailedAsync() => player.SendPlaceExtendedAsync(false);
}
