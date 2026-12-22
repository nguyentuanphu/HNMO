// <copyright file="IGensViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Gens;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the own gens.
/// </summary>
public interface IGensViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the result of joining.</summary>
    /// <param name="result">The result.</param>
    /// <param name="gens">The gens.</param>
    /// <returns>The task.</returns>
    ValueTask ShowJoinResultAsync(GensJoinResult result, GensType gens);

    /// <summary>Shows the result of leaving.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowLeaveResultAsync(GensLeaveResult result);

    /// <summary>Shows the result of asking for the reward.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRewardResultAsync(GensRewardResult result);

    /// <summary>Shows the current values of the own gens.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowGensInfoAsync();
}
