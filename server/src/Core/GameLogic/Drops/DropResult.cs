// <copyright file="DropResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// What a kill or a box gives.
/// </summary>
/// <param name="Items">The items.</param>
/// <param name="Money">The money; 0 if there is none.</param>
/// <param name="DropEffect">The drop effect of a box or an event, if any.</param>
public sealed record DropResult(IReadOnlyList<GeneratedItem> Items, uint Money, ItemDropEffect? DropEffect = null);
