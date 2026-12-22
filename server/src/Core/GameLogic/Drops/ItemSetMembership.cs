// <copyright file="ItemSetMembership.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The place of an item in an item set.
/// </summary>
/// <param name="IsAncient">Whether it is an ancient set.</param>
/// <param name="BonusOption">The bonus option of the item in the set, if any.</param>
public sealed record ItemSetMembership(bool IsAncient, DropOption? BonusOption = null);
