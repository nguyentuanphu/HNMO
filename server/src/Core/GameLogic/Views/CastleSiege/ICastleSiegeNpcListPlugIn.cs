// <copyright file="ICastleSiegeNpcListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Shows the gates or the statues of the castle to those who look after it.</summary>
public interface ICastleSiegeNpcListPlugIn : IViewPlugIn
{
    /// <summary>Shows the list.</summary>
    /// <param name="npcs">The gates or statues, also those which are destroyed. It's empty for a player who may not see them.</param>
    /// <returns>The task.</returns>
    ValueTask ShowNpcListAsync(IReadOnlyList<CastleSiegeNpcInfo> npcs);
}
