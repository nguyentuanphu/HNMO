// <copyright file="SkillHitState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Says whether a hit belongs to a use of a skill.</summary>
public enum SkillHitState
{
    /// <summary>There was no such use.</summary>
    Unknown,

    /// <summary>The use was too long ago.</summary>
    TooOld,

    /// <summary>The hit belongs to a use.</summary>
    Valid,
}
