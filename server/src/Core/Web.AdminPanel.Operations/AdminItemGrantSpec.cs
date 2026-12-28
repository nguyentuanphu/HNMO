// <copyright file="AdminItemGrantSpec.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Item specification for <see cref="LiveGameOperations.GiveItemAsync"/> (§2.4.2).</summary>
/// <param name="Group">The item group.</param>
/// <param name="Number">The item number.</param>
/// <param name="Level">The item level.</param>
/// <param name="Durability">The item durability.</param>
/// <param name="HasLuck">Whether the item has luck.</param>
/// <param name="HasSkill">Whether the item has skill.</param>
/// <param name="ExcellentOptions">The excellent option bitmask.</param>
/// <param name="AncientSet">The ancient set identifier.</param>
/// <param name="AncientBonusLevel">The ancient bonus level.</param>
/// <param name="GrantedBy">Optional granting admin identifier.</param>
/// <param name="GrantReason">Optional grant reason.</param>
/// <param name="Bound">Whether the item is character-bound.</param>
public sealed record AdminItemGrantSpec(
    byte Group,
    short Number,
    byte Level = 0,
    byte Durability = 1,
    bool HasLuck = false,
    bool HasSkill = false,
    int ExcellentOptions = 0,
    int AncientSet = 0,
    int AncientBonusLevel = 1,
    string? GrantedBy = null,
    string? GrantReason = null,
    bool? Bound = null);
