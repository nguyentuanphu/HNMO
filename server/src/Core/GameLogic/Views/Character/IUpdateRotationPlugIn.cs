// <copyright file="IUpdateRotationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the direction in which the character looks.
/// </summary>
public interface IUpdateRotationPlugIn : IViewPlugIn
{
    /// <summary>Shows the current direction.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateRotationAsync();
}
