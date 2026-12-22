// <copyright file="BoxDropItemGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// A drop group of a box or an event: it draws the item level from a range and can give a fixed amount of money.
/// </summary>
public sealed class BoxDropItemGroup : DropGroupRule
{
    /// <summary>Gets the lowest item level.</summary>
    public int MinimumLevel { get; init; }

    /// <summary>Gets the highest item level.</summary>
    public int MaximumLevel { get; init; }

    /// <summary>Gets the amount of money of a money group.</summary>
    public uint MoneyAmount { get; init; }

    /// <summary>Gets the drop effect.</summary>
    public ItemDropEffect DropEffect { get; init; }
}
