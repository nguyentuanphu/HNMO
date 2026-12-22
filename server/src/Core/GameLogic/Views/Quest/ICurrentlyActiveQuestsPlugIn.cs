// <copyright file="ICurrentlyActiveQuestsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

/// <summary>
/// Shows the running quests.
/// </summary>
public interface ICurrentlyActiveQuestsPlugIn : IViewPlugIn
{
    /// <summary>Shows the list.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowActiveQuestsAsync();
}
