// <copyright file="IQuestCompletionResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Interface of a view whose implementation informs about the requested quest completion.
/// </summary>
/// <remarks>
/// Could send C1A2 and C1F60D.
/// </remarks>
public interface IQuestCompletionResponsePlugIn : IViewPlugIn
{
    /// <summary>
    /// Shows if the specified quest was completed.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <remarks>
    /// The success/state of the quest can be determined by inspecting the player object.
    /// </remarks>
    ValueTask QuestCompletedAsync(QuestDefinition quest);

    /// <summary>
    /// Shows that the quest wasn't completed, because its money reward would exceed the money limit of the inventory.
    /// </summary>
    /// <param name="quest">The quest.</param>
    /// <remarks>
    /// View plug-ins which don't implement it show nothing.
    /// </remarks>
    ValueTask MoneyLimitReachedAsync(QuestDefinition quest) => ValueTask.CompletedTask;
}