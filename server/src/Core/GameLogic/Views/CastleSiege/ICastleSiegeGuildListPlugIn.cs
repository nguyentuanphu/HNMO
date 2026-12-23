// <copyright file="ICastleSiegeGuildListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Shows the guilds which take part in the siege.</summary>
public interface ICastleSiegeGuildListPlugIn : IViewPlugIn
{
    /// <summary>Shows the guilds.</summary>
    /// <param name="result">The result: 1 if there are guilds, otherwise 2.</param>
    /// <param name="guilds">The guilds.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildListAsync(byte result, IReadOnlyCollection<CastleSiegeGuildParticipant> guilds);
}
