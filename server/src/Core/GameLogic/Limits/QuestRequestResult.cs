// <copyright file="QuestRequestResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The answer to a player who selects or starts a quest.</summary>
public enum QuestRequestResult
{
    /// <summary>The player can go on.</summary>
    Allowed,

    /// <summary>The player can't have this quest.</summary>
    Refused,

    /// <summary>Another quest of the group is active. The player sees its progress.</summary>
    ShowActiveQuest,

    /// <summary>The player can't pay for the start.</summary>
    NotEnoughMoney,
}
