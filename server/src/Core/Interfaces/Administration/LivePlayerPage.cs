// <copyright file="LivePlayerPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A part of the list of players.</summary>
/// <param name="Total">The number of all players.</param>
/// <param name="Players">The players of this part.</param>
public sealed record LivePlayerPage(int Total, IReadOnlyList<LivePlayerInfo> Players);
