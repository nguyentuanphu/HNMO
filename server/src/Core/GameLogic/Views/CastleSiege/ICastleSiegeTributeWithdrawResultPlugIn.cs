// <copyright file="ICastleSiegeTributeWithdrawResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows the result of taking the collected money.
/// </summary>
public interface ICastleSiegeTributeWithdrawResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="amount">The amount.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTributeWithdrawResultAsync(CastleSiegeRequestResult result, long amount);
}
