// <copyright file="ICastleSiegeOwnershipChangePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows that the castle has a new owner.
/// </summary>
public interface ICastleSiegeOwnershipChangePlugIn : IViewPlugIn
{
    /// <summary>Shows the new owner.</summary>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The task.</returns>
    ValueTask ShowOwnershipChangeAsync(string guildName);
}
