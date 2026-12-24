// <copyright file="QuestRewardType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

/// <summary>
/// The types of quest rewards.
/// </summary>
public enum QuestRewardType
{
    /// <summary>No type is defined.</summary>
    Undefined = 0,

    /// <summary>Experience.</summary>
    Experience = 1,

    /// <summary>Money.</summary>
    Money = 2,

    /// <summary>An item.</summary>
    Item = 3,

    /// <summary>Contribution points of the gens. The value is their number.</summary>
    GensAttribution = 4,

    /// <summary>Level-up points.</summary>
    LevelUpPoints = 5,

    /// <summary>The evolution of the character from first to second.</summary>
    CharacterEvolutionFirstToSecond = 6,

    /// <summary>The evolution of the character from second to third.</summary>
    CharacterEvolutionSecondToThird = 7,

    /// <summary>An attribute.</summary>
    Attribute = 8,

    /// <summary>A skill.</summary>
    Skill = 9,
}
