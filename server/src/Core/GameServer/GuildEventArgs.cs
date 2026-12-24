// <copyright file="GuildEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

/// <summary>Says which guild an event is about.</summary>
/// <param name="guildId">The number of the guild.</param>
public class GuildEventArgs(uint guildId) : EventArgs
{
    /// <summary>Gets the number of the guild.</summary>
    public uint GuildId { get; } = guildId;
}
