// <copyright file="IDuelEndedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>
/// Shows that a duel is over.
/// </summary>
public interface IDuelEndedPlugIn : IViewPlugIn
{
    /// <summary>Shows the end.</summary>
    /// <returns>The task.</returns>
    ValueTask DuelEndedAsync();
}
