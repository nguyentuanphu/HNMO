// <copyright file="IGuildRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>What the host and other parts of the game say about guilds.</summary>
public interface IGuildRules
{
    /// <summary>Gets the level which a character needs to found a guild.</summary>
    int MinimumLevelToCreate { get; }

    /// <summary>Checks whether a new guild may have a name.</summary>
    /// <param name="name">The name.</param>
    /// <returns><c>false</c> if it contains a banned word.</returns>
    ValueTask<bool> IsNameAllowedAsync(string name);

    /// <summary>Checks whether a guild owns the castle.</summary>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns><c>true</c> if it does.</returns>
    ValueTask<bool> OwnsCastleAsync(uint guildId);
}
