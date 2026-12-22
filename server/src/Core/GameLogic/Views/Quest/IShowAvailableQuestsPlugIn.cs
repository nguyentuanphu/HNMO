// <copyright file="IShowAvailableQuestsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

/// <summary>
/// Shows the quests which an NPC offers.
/// </summary>
public interface IShowAvailableQuestsPlugIn : IViewPlugIn
{
    /// <summary>Shows the list.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowAvailableQuestsAsync();
}
