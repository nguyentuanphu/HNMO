// <copyright file="GuildMemberStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The guild of a character and the position in it.</summary>
/// <param name="guildId">The identifier of the guild.</param>
/// <param name="position">The position.</param>
public class GuildMemberStatus(uint guildId, GuildPosition position)
{
    /// <summary>Gets the identifier of the guild.</summary>
    public uint GuildId { get; } = guildId;

    /// <summary>Gets the position.</summary>
    public GuildPosition Position { get; } = position;
}
