// <copyright file="GuildWarContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

/// <summary>A war between two guilds as one of them sees it.</summary>
public sealed class GuildWarContext
{
    internal GuildWarContext(GuildWarMatch match, GuildWarTeam team, uint guildId, string enemyGuildName)
    {
        this.Match = match;
        this.Team = team;
        this.GuildId = guildId;
        this.EnemyGuildName = enemyGuildName;
    }

    /// <summary>Gets the kind of the war.</summary>
    public GuildWarType WarType => this.Match.WarType;

    /// <summary>Gets the points.</summary>
    public GuildWarScore Score => this.Match.Score;

    /// <summary>Gets how far the war is.</summary>
    public GuildWarState State => this.Match.State;

    /// <summary>Gets the side of the guild.</summary>
    public GuildWarTeam Team { get; }

    /// <summary>Gets the number of the own guild.</summary>
    public uint GuildId { get; }

    /// <summary>Gets the name of the other guild.</summary>
    public string EnemyGuildName { get; }

    internal GuildWarMatch Match { get; }
}
