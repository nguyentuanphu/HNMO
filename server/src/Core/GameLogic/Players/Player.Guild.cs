// <copyright file="Player.Guild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.GuildWar;
using HNMO.Interfaces;

/// <content>The guild of the character.</content>
public partial class Player
{
    private volatile GuildMemberStatus? _guildStatus;
    private volatile GuildWarContext? _guildWarContext;

    /// <summary>
    /// Gets or sets the guild and the position of the character; <c>null</c> without a guild. The guild server tells it after the
    /// character has come into the world. It ends when the character leaves the game, and can't be set after that. Whoever isn't in the
    /// guild any more doesn't fight for it either.
    /// </summary>
    public GuildMemberStatus? GuildStatus
    {
        get => this._guildStatus;
        set
        {
            lock (this._lock)
            {
                if (value is not null && this._loaded is not { IsLeaving: false })
                {
                    return;
                }

                this._guildStatus = value;
            }

            if (this._guildWarContext is { } war && war.GuildId != value?.GuildId)
            {
                war.Match.Leave(this);
            }
        }
    }

    /// <summary>Gets or sets who has asked last whether it may join the guild, until there is an answer.</summary>
    public Player? LastGuildRequester { get; set; }

    /// <summary>
    /// Gets the war between guilds in which the player fights, or for which there is an open question. The last one stays after its end,
    /// see <see cref="GuildWarContext.State"/>.
    /// </summary>
    public GuildWarContext? GuildWarContext => this._guildWarContext;

    /// <summary>Gets a value indicating whether the player fights in a war between guilds, or is asked for one, or has asked.</summary>
    public bool IsInGuildWar => this._guildWarContext is { State: not GuildWarState.Ended };

    /// <summary>Gets a value indicating whether the player leads a guild.</summary>
    internal bool IsGuildMaster => this._guildStatus?.Position == GuildPosition.GuildMaster;

    /// <summary>Determines whether two players fight against each other in a war between guilds.</summary>
    /// <param name="other">The other player.</param>
    /// <returns><c>true</c> if so.</returns>
    public bool IsGuildWarOpponent(Player other)
        => this._guildWarContext is { State: GuildWarState.Started } war && other._guildWarContext is { } otherWar && otherWar != war && otherWar.Match == war.Match;

    /// <summary>Determines whether the guilds of two players are hostile.</summary>
    /// <param name="other">The other player.</param>
    /// <returns><c>true</c> if so.</returns>
    public bool IsGuildRival(Player other)
        => this._guildStatus is { } own && other._guildStatus is { } status && this.GameContext is IGameServerContext server && server.AreGuildsRival(own.GuildId, status.GuildId);

    /// <summary>Enters a war between guilds. Only the war calls it.</summary>
    /// <param name="context">The war.</param>
    /// <returns><c>false</c> without a character in the world, or if there is a war already.</returns>
    internal bool TryEnterGuildWar(GuildWarContext context)
    {
        lock (this._lock)
        {
            if (this.IsInGuildWar || this._guildStatus?.GuildId != context.GuildId || this._loaded is not { IsLeaving: false })
            {
                return false;
            }

            this._guildWarContext = context;
            return true;
        }
    }

    /// <summary>Leaves a war between guilds. Only the war calls it.</summary>
    /// <param name="context">The war.</param>
    internal void LeaveGuildWar(GuildWarContext context)
    {
        lock (this._lock)
        {
            if (this._guildWarContext == context)
            {
                this._guildWarContext = null;
            }
        }
    }
}
