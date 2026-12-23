// <copyright file="IUpdateRotationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows the rotation of the own character.
/// </summary>
public interface IUpdateRotationPlugIn : IViewPlugIn
{
    /// <summary>Shows the current rotation.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateRotationAsync();
}
