// <copyright file="ITeleportPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows a teleport on the same map.
/// </summary>
public interface ITeleportPlugIn : IViewPlugIn
{
    /// <summary>Shows the character at its new position.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowTeleportedAsync();
}
