// <copyright file="IQuestCompletionResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Shows that a quest is done.
/// </summary>
public interface IQuestCompletionResponsePlugIn : IViewPlugIn
{
    /// <summary>Shows it.</summary>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    ValueTask QuestCompletedAsync(QuestDefinition quest);
}
