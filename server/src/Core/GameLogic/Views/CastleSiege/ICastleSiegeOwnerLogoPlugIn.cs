// <copyright file="ICastleSiegeOwnerLogoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows the logo of the guild which owns the castle.
/// </summary>
public interface ICastleSiegeOwnerLogoPlugIn : IViewPlugIn
{
    /// <summary>Shows the logo.</summary>
    /// <param name="logo">The logo.</param>
    /// <returns>The task.</returns>
    ValueTask ShowOwnerLogoAsync(ReadOnlyMemory<byte> logo);
}
