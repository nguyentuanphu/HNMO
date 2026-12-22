// <copyright file="IUpdateMasterStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the master level and what belongs to it.
/// </summary>
public interface IUpdateMasterStatsPlugIn : IViewPlugIn
{
    /// <summary>Shows the current values.</summary>
    /// <returns>The task.</returns>
    ValueTask SendMasterStatsAsync();
}
