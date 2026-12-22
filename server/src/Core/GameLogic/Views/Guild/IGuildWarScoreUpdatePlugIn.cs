// <copyright file="IGuildWarScoreUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the score of the guild war.
/// </summary>
public interface IGuildWarScoreUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows the current score.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateScoreAsync();
}
