// <copyright file="ElementalGateResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The result of the resistance of a target against the effects of a skill.
/// </summary>
public enum ElementalGateResult
{
    /// <summary>The skill has no element which could be resisted.</summary>
    NotApplicable,

    /// <summary>The target resisted.</summary>
    Resisted,

    /// <summary>The effects of the skill work.</summary>
    Passed,
}
