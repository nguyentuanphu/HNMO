// <copyright file="QuestConstants.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Quests;

using HNMO.GameLogic.PlayerActions.Quests;

/// <summary>
/// Static class which holds some constant values about quests.
/// </summary>
public static class QuestConstants
{
    /// <summary>
    /// Gets the quest group for the legacy quest system.
    /// </summary>
    /// <value>
    /// The quest group for the legacy quest system.
    /// </value>
    public static short LegacyQuestGroup => QuestExtensions.ClassQuestGroup;
}