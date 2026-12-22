// <copyright file="ItemSpecification.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Describes an item which an administrator gives to a player.</summary>
/// <param name="Group">The group.</param>
/// <param name="Number">The number.</param>
/// <param name="Level">The level.</param>
/// <param name="Skill">If set to <c>true</c>, it has its skill.</param>
/// <param name="Luck">If set to <c>true</c>, it has luck.</param>
/// <param name="OptionLevel">The level of the normal option.</param>
/// <param name="ExcellentOptions">The excellent options.</param>
/// <param name="AncientSet">The ancient set.</param>
/// <param name="AncientBonusLevel">The level of the ancient bonus.</param>
public sealed record ItemSpecification(byte Group, short Number, byte Level = 0, bool Skill = false, bool Luck = false, byte OptionLevel = 0, byte ExcellentOptions = 0, byte AncientSet = 0, byte AncientBonusLevel = 1)
{
    /// <summary>Gets the name of the administrator.</summary>
    public string? GrantedBy { get; init; }

    /// <summary>Gets the reason.</summary>
    public string? GrantReason { get; init; }

    /// <summary>Gets a value indicating whether the item is bound to its owner, if that is decided.</summary>
    public bool? Bound { get; init; }
}
