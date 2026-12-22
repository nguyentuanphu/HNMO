// <copyright file="LivePlayerPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A part of the list of players.</summary>
/// <param name="Items">The players of this part.</param>
/// <param name="Total">The number of all players.</param>
public sealed record LivePlayerPage(IReadOnlyList<LivePlayerInfo> Items, int Total);
