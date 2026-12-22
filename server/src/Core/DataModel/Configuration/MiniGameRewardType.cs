// <copyright file="MiniGameRewardType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The types of rewards of mini games.
/// </summary>
public enum MiniGameRewardType
{
    /// <summary>No type is defined.</summary>
    Undefined = 0,

    /// <summary>Money.</summary>
    Money = 1,

    /// <summary>Experience.</summary>
    Experience = 2,

    /// <summary>Experience for the remaining seconds.</summary>
    ExperiencePerRemainingSeconds = 3,

    /// <summary>An item.</summary>
    Item = 4,

    /// <summary>A dropped item.</summary>
    ItemDrop = 5,

    /// <summary>Score.</summary>
    Score = 6,
}
