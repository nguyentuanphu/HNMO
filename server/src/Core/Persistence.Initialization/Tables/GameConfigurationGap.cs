// <copyright file="GameConfigurationGap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

/// <summary>Something which a stored configuration doesn't have, although each version of the game has it.</summary>
/// <param name="Table">The name of the table.</param>
/// <param name="Column">The column which is empty; <c>null</c> if the whole table is empty.</param>
/// <param name="Rows">The rows whose column is empty. If there are none, the column is empty in all rows.</param>
public sealed record GameConfigurationGap(string Table, string? Column, IReadOnlyList<string> Rows);
