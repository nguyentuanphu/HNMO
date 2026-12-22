// <copyright file="IShowAllianceListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

using HNMO.Interfaces;

/// <summary>
/// Shows the alliance.
/// </summary>
public interface IShowAllianceListPlugIn : IViewPlugIn
{
    /// <summary>Shows its guilds.</summary>
    /// <param name="guilds">The guilds.</param>
    /// <returns>The task.</returns>
    ValueTask ShowListAsync(IEnumerable<AllianceGuildEntry> guilds);
}
