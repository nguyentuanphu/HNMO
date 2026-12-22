// <copyright file="GuildMembership.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.Interfaces;

/// <summary>The guild of a character and the position in it.</summary>
/// <param name="GuildId">The identifier of the guild.</param>
/// <param name="GuildName">The name of the guild.</param>
/// <param name="Position">The position.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record GuildMembership(Guid GuildId, string GuildName, GuildPosition Position);
