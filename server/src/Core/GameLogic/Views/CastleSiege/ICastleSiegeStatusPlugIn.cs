// <copyright file="ICastleSiegeStatusPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Shows how far the siege is.</summary>
public interface ICastleSiegeStatusPlugIn : IViewPlugIn
{
    /// <summary>Shows the status.</summary>
    /// <param name="status">The status; <c>null</c> if there is no siege.</param>
    /// <returns>The task.</returns>
    ValueTask ShowStatusAsync(CastleSiegeStatus? status);
}
