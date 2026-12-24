// <copyright file="Player.Guild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <content>The guild of the character.</content>
public partial class Player
{
    private volatile GuildMemberStatus? _guildStatus;
    private volatile GuildWarContext? _guildWarContext;
    private GuildRelationshipQuestion? _guildRelationshipQuestion;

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

    /// <summary>Gets a value indicating whether another guild master waits for an answer about a relation of the guilds.</summary>
    internal bool HasGuildRelationshipQuestion
    {
        get
        {
            lock (this._lock)
            {
                return this._guildRelationshipQuestion is { IsOpen: true };
            }
        }
    }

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

    /// <summary>Takes the player out of its guild, after it and everybody who sees it were told.</summary>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns>A task which ends when they were told and the player isn't a member any more.</returns>
    /// <remarks>
    /// The clients are told first, because they get the position which the player had. A client which doesn't answer can't hold it up for long.
    /// Unconfirmed: the limit of five seconds.
    /// </remarks>
    public async ValueTask LeaveGuildAsync(uint guildId)
    {
        if (this._guildStatus is not { } status || status.GuildId != guildId)
        {
            return;
        }

        var observers = await this.GetObserversAsync().ConfigureAwait(false);
        var told = Task.WhenAll(observers.Append(this).Select(x => x.InvokeViewPlugInAsync<IPlayerLeftGuildPlugIn>(view => view.PlayerLeftGuildAsync(this)).AsTask()));
        using var isDone = new CancellationTokenSource();
        await Task.WhenAny(told, this.GameContext.Clock.Delay(TimeSpan.FromSeconds(5), isDone.Token)).ConfigureAwait(false);
        await isDone.CancelAsync().ConfigureAwait(false);
        if (this._guildStatus == status)
        {
            this.GuildStatus = null;
        }
    }

    /// <summary>Notes the question of another guild master, if there is no other one.</summary>
    /// <param name="question">The question.</param>
    /// <returns><c>true</c>, if the player can be asked.</returns>
    internal bool TryAskForGuildRelationship(GuildRelationshipQuestion question)
    {
        lock (this._lock)
        {
            if (this._guildRelationshipQuestion is { IsOpen: true } || !this.IsGuildMaster)
            {
                return false;
            }

            this._guildRelationshipQuestion = question;
            return true;
        }
    }

    /// <summary>Gets the question of another guild master and forgets it.</summary>
    /// <param name="relationshipType">The kind of relation which the answer names.</param>
    /// <param name="requestType">Whether it should begin or end, as the answer says.</param>
    /// <returns>The question; <c>null</c> if there is no such one.</returns>
    internal GuildRelationshipQuestion? TakeGuildRelationshipQuestion(GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        lock (this._lock)
        {
            if (this._guildRelationshipQuestion is not { IsOpen: true } question || question.RelationshipType != relationshipType || question.RequestType != requestType)
            {
                return null;
            }

            this._guildRelationshipQuestion = null;
            return question;
        }
    }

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
