// <copyright file="IQuestProgressPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Shows how far a quest is.
/// </summary>
public interface IQuestProgressPlugIn : IViewPlugIn
{
    /// <summary>Shows the progress.</summary>
    /// <param name="quest">The quest.</param>
    /// <param name="wasProgressionRequested">If set to <c>true</c>, the client has asked for it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowQuestProgressAsync(QuestDefinition quest, bool wasProgressionRequested);
}
