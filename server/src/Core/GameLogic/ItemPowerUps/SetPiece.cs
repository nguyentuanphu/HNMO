// <copyright file="SetPiece.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A worn item which can belong to sets.
/// </summary>
/// <typeparam name="TOption">The type of the options.</typeparam>
/// <param name="Kind">Identifies the kind of item.</param>
/// <param name="Level">The level of the item.</param>
/// <param name="PossibleSets">The sets to which this kind of item can belong.</param>
/// <param name="AssignedSets">The sets to which this single item belongs, like an ancient set.</param>
public sealed record SetPiece<TOption>(object Kind, int Level, IReadOnlyList<ItemSet<TOption>> PossibleSets, IReadOnlyList<ItemSet<TOption>> AssignedSets);
