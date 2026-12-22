// <copyright file="IRespawnAfterDeathPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows the return after a death.
/// </summary>
public interface IRespawnAfterDeathPlugIn : IViewPlugIn
{
    /// <summary>Shows the character at its new position.</summary>
    /// <returns>The task.</returns>
    ValueTask RespawnAsync();
}
