// <copyright file="IQuestCancelledPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Shows that a quest was given up.
/// </summary>
public interface IQuestCancelledPlugIn : IViewPlugIn
{
    /// <summary>Shows it.</summary>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    ValueTask QuestCancelledAsync(QuestDefinition quest);
}
