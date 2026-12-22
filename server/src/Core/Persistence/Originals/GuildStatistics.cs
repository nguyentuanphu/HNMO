// <copyright file="GuildStatistics.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The numbers of guilds and alliances.</summary>
/// <param name="GuildCount">The number of guilds.</param>
/// <param name="AllianceCount">The number of alliances.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record GuildStatistics(int GuildCount, int AllianceCount);
