// <copyright file="GuildRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;

/// <summary>A stand-in for the rules of HNMO about guilds: the default values, without a list of banned words and without a castle.</summary>
public sealed class GuildRules : IGuildRules
{
    /// <summary>Gets the only instance.</summary>
    public static GuildRules Instance { get; } = new();

    /// <inheritdoc />
    public int MinimumLevelToCreate => 150;

    /// <inheritdoc />
    public ValueTask<bool> IsNameAllowedAsync(string name) => new(true);

    /// <inheritdoc />
    public ValueTask<bool> OwnsCastleAsync(uint guildId) => new(false);
}
