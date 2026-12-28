// <copyright file="IClearMasterRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Provides effective settings for clearing master skills.</summary>
public interface IClearMasterRules
{
    /// <summary>Gets the active settings for <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The clear-master configuration.</returns>
    ClearMasterSettings GetSettings(IGameContext context);
}
