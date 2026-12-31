// <copyright file="GuildWarMatch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// A war between two guilds. It's one object for both, so that both always begin and end together. Its lock comes before the one of a
/// player.
/// </summary>
internal sealed class GuildWarMatch
{
    /// <summary>The time for the answer. Without it, both guild masters could never have a war again after a question without any answer.</summary>
    /// <remarks>Unconfirmed: how long it is.</remarks>
    internal static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(60);

    private static readonly ConditionalWeakTable<IGuildServer, ConcurrentDictionary<Guid, PendingGuildWarVictory>> PendingVictories = new();

    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _answered = new();
    private readonly Dictionary<Player, GuildWarContext> _participants = [];
    private readonly IGuildServer _guildServer;
    private readonly Player _asked;
    private readonly Player _requester;
    private readonly GuildWarContext _first;
    private readonly GuildWarContext _second;

    // It's only changed under the lock, but read without it.
    private volatile GuildWarState _state = GuildWarState.Requested;

    private GuildWarMatch(GuildWarType warType, IGuildServer guildServer, (Player Master, uint GuildId, string Name) asked, (Player Master, uint GuildId, string Name) requester)
    {
        this.MatchId = Guid.CreateVersion7();
        this.WarType = warType;
        this.Score = new(warType == GuildWarType.Soccer ? 100 : 20);
        this._guildServer = guildServer;
        this._asked = asked.Master;
        this._requester = requester.Master;
        this._first = new(this, GuildWarTeam.First, asked.GuildId, requester.Name);
        this._second = new(this, GuildWarTeam.Second, requester.GuildId, asked.Name);
    }

    /// <summary>Gets the unique identifier of this match for idempotent victory persistence.</summary>
    public Guid MatchId { get; }

    /// <summary>Gets the kind of the war.</summary>
    public GuildWarType WarType { get; }

    /// <summary>Gets the points.</summary>
    public GuildWarScore Score { get; }

    /// <summary>Gets how far the war is.</summary>
    public GuildWarState State => this._state;

    /// <summary>Gets what happens on the ground, if they play soccer.</summary>
    public SoccerBattle? Battle { get; private set; }

    /// <summary>Asks another guild master for a war, and tells the requester that it was asked.</summary>
    /// <param name="warType">The kind of the war.</param>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="asked">Who is asked, with the guild.</param>
    /// <param name="requester">Who asks, with the guild.</param>
    /// <returns><c>false</c> if one of both already is in a war, or was asked for one.</returns>
    public static bool TryRequest(GuildWarType warType, IGuildServer guildServer, (Player Master, uint GuildId, string Name) asked, (Player Master, uint GuildId, string Name) requester)
        => new GuildWarMatch(warType, guildServer, asked, requester).TryRequest(requester.Name);

    /// <summary>Answers with no.</summary>
    /// <param name="player">Who answers.</param>
    public void Refuse(Player player)
    {
        lock (this._lock)
        {
            if (player == this._asked)
            {
                this.CancelRequest();
            }
        }
    }

    /// <summary>Answers with yes.</summary>
    /// <param name="player">Who answers.</param>
    /// <param name="field">The map for a soccer match, if there is one.</param>
    public void Accept(Player player, SoccerGameMap? field)
    {
        lock (this._lock)
        {
            if (player != this._asked || this._state != GuildWarState.Requested)
            {
                return;
            }

            if (this.WarType == GuildWarType.Soccer
                && (this.Battle = field is null ? null : SoccerBattle.TryBegin(field, player.GameContext, this.AddGoal)) is null)
            {
                this.CancelRequest();
                return;
            }

            _ = this._answered.CancelAsync();
            this._state = GuildWarState.Started;
            this.AddTeam(this._asked, this._first);
            this.AddTeam(this._requester, this._second);
            if (this.Battle is { } battle)
            {
                this._requester.RunInBackground(battle.AddBallAsync);
            }

            this.ShowScore();
        }
    }

    /// <summary>Counts a kill.</summary>
    /// <param name="killer">Who has killed.</param>
    /// <param name="killed">Who was killed.</param>
    public void AddKill(Player killer, Player killed)
    {
        lock (this._lock)
        {
            if (this._participants.TryGetValue(killer, out var context)
                && this._participants.TryGetValue(killed, out var other)
                && context != other)
            {
                this.AddPoints(context.Team, killed.IsGuildMaster ? 2 : 1);
            }
        }
    }

    /// <summary>Takes a player out who has left the game or the guild. Without its guild master, no guild can go on.</summary>
    /// <param name="player">The player.</param>
    /// <remarks>Unconfirmed: that a war ends without any winner when a guild master leaves.</remarks>
    public void Leave(Player player)
    {
        lock (this._lock)
        {
            if (this._state == GuildWarState.Requested)
            {
                this.CancelRequest();
            }
            else if (this._state == GuildWarState.Started && this._participants.Remove(player, out var context))
            {
                player.LeaveGuildWar(context);
                this.Battle?.SendAway(player);
                if (this.WarType == GuildWarType.Soccer)
                {
                    if (this._participants.Count == 0 || (this.Battle is { } battle && !battle.HasAnyPlayerOnField(this._participants.Keys)))
                    {
                        this.ShowScore();
                        this.End(x => x.Team == context.Team ? GuildWarResult.CancelledWar : GuildWarResult.OtherGuildMasterCancelledWar);
                    }
                }
                else if (player == this._asked || player == this._requester)
                {
                    this.ShowScore();
                    this.End(x => x.Team == context.Team ? GuildWarResult.CancelledWar : GuildWarResult.OtherGuildMasterCancelledWar);
                }
            }
            else
            {
                // It's over.
            }
        }
    }

    /// <summary>Gets the count of queued guild war or battle soccer victories awaiting retry for <paramref name="guildServer"/>.</summary>
    /// <param name="guildServer">The guild server.</param>
    /// <returns>The number of pending victory entries.</returns>
    internal static int GetPendingVictoryCount(IGuildServer guildServer)
        => PendingVictories.TryGetValue(guildServer, out var queue) ? queue.Count : 0;

    /// <summary>Retries all queued guild war and battle soccer victories for <paramref name="guildServer"/> using their original match identifiers.</summary>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The number of pending victory entries confirmed and removed.</returns>
    internal static async ValueTask<int> FlushPendingVictoriesAsync(IGuildServer guildServer, ILogger logger)
    {
        if (!PendingVictories.TryGetValue(guildServer, out var queue) || queue.IsEmpty)
        {
            return 0;
        }

        var flushed = 0;
        foreach (var (_, pending) in queue.ToArray())
        {
            try
            {
                await TrySaveVictoryAsync(guildServer, pending).ConfigureAwait(false);
                if (queue.TryRemove(pending.OperationId, out _))
                {
                    flushed++;
                }
            }
#pragma warning disable CA1031 // Failed retry entries must remain queued for a subsequent retry.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogWarning(ex, "Pending guild war victory retry failed for guild {GuildId} (match {MatchId}); keeping queued.", pending.GuildId, pending.OperationId);
            }
        }

        return flushed;
    }

    private static ValueTask TrySaveVictoryAsync(IGuildServer guildServer, PendingGuildWarVictory pending)
        => guildServer is IIdempotentGuildScoreServer idempotent
            ? idempotent.IncreaseGuildScoreAsync(pending.GuildId, pending.Amount, pending.OperationId)
            : guildServer.IncreaseGuildScoreAsync(pending.GuildId, pending.Amount);

    private static void EnqueuePendingVictory(IGuildServer guildServer, PendingGuildWarVictory pending)
        => PendingVictories.GetOrCreateValue(guildServer)[pending.OperationId] = pending;

    private static void RemovePendingVictory(IGuildServer guildServer, Guid operationId)
    {
        if (PendingVictories.TryGetValue(guildServer, out var queue))
        {
            _ = queue.TryRemove(operationId, out _);
        }
    }

    private bool TryRequest(string requesterName)
    {
        lock (this._lock)
        {
            if (!this._requester.TryEnterGuildWar(this._second))
            {
                return false;
            }

            if (!this._asked.TryEnterGuildWar(this._first))
            {
                this._requester.LeaveGuildWar(this._second);
                return false;
            }

            // Under the lock, so that no answer can come before it.
            this._requester.Show<IShowShowGuildWarRequestResultPlugIn>(x => x.ShowResultAsync(GuildWarRequestResult.RequestSentToGuildMaster));
            this._asked.Show<IShowGuildWarRequestPlugIn>(x => x.ShowRequestAsync(requesterName, this.WarType));
        }

        this._requester.RunInBackground(this.WaitForAnswerAsync);
        return true;
    }

    private async ValueTask WaitForAnswerAsync()
    {
        try
        {
            await this._requester.GameContext.Clock.Delay(AnswerTime, this._answered.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (this._lock)
        {
            this.CancelRequest();
        }
    }

    private void CancelRequest()
    {
        if (this._state != GuildWarState.Requested)
        {
            return;
        }

        this._state = GuildWarState.Ended;
        _ = this._answered.CancelAsync();
        this._asked.LeaveGuildWar(this._first);
        this._requester.LeaveGuildWar(this._second);
        this._requester.Show<IShowShowGuildWarRequestResultPlugIn>(x => x.ShowResultAsync(GuildWarRequestResult.Failed));
    }

    /// <summary>Lets a guild master and those members of the guild take part who are in the same party.</summary>
    private void AddTeam(Player master, GuildWarContext context)
    {
        this._participants.Add(master, context);
        foreach (var member in master.Party?.PartyList.OfType<Player>() ?? [])
        {
            if (member != master && member.GuildStatus?.GuildId == context.GuildId && member.TryEnterGuildWar(context))
            {
                this._participants.Add(member, context);
            }
        }

        foreach (var (player, _) in this._participants.Where(x => x.Value == context))
        {
            player.Show<IShowGuildWarDeclaredPlugIn>(x => x.ShowDeclaredAsync());
            this.Battle?.Bring(player, context.Team);
        }
    }

    private void AddGoal(GuildWarTeam team)
    {
        lock (this._lock)
        {
            this.AddPoints(team, 20);
        }
    }

    private void AddPoints(GuildWarTeam team, int points)
    {
        if (!this.Score.AddPoints(team, points))
        {
            return;
        }

        this.ShowScore();
        if (this.Score.Winners is { } winners)
        {
            var (master, guildId) = winners == GuildWarTeam.First ? (this._asked, this._first.GuildId) : (this._requester, this._second.GuildId);
            master.RunInBackground(() => this.RecordVictoryAsync(master, guildId));
            this.End(x => x.Team == winners ? GuildWarResult.Won : GuildWarResult.Lost);
        }
    }

    private async ValueTask RecordVictoryAsync(Player master, uint guildId)
    {
        var pending = new PendingGuildWarVictory(this.MatchId, guildId, 1);
        try
        {
            await TrySaveVictoryAsync(this._guildServer, pending).ConfigureAwait(false);
            RemovePendingVictory(this._guildServer, pending.OperationId);
            await FlushPendingVictoriesAsync(this._guildServer, master.Logger).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // Victory persistence retries once and queues on failure.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            master.Logger.LogWarning(ex, "Failed to save guild war victory for guild {GuildId} (match {MatchId}); retrying once.", guildId, this.MatchId);
        }

        try
        {
            await TrySaveVictoryAsync(this._guildServer, pending).ConfigureAwait(false);
            RemovePendingVictory(this._guildServer, pending.OperationId);
            await FlushPendingVictoriesAsync(this._guildServer, master.Logger).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Final failure must remain queued without crashing the server loop.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EnqueuePendingVictory(this._guildServer, pending);
            master.Logger.LogError(ex, "Failed to save guild war victory for guild {GuildId} (match {MatchId}) after retry; queued for retry.", guildId, this.MatchId);
        }
    }

    private void ShowScore()
    {
        foreach (var player in this._participants.Keys)
        {
            player.Show<IGuildWarScoreUpdatePlugIn>(x => x.UpdateScoreAsync());
        }
    }

    /// <summary>
    /// Ends the war for everybody. The players still know it, because the client may just be told about the last points. It doesn't
    /// prevent the next one.
    /// </summary>
    private void End(Func<GuildWarContext, GuildWarResult> getResult)
    {
        this._state = GuildWarState.Ended;
        foreach (var (player, context) in this._participants)
        {
            player.Show<IShowGuildWarResultPlugIn>(x => x.ShowResultAsync(context.EnemyGuildName, getResult(context)));
            this.Battle?.SendAway(player);
        }

        if (this.Battle is { } battle)
        {
            this._requester.RunInBackground(battle.End());
        }

        this._participants.Clear();
    }

    private sealed record PendingGuildWarVictory(Guid OperationId, uint GuildId, int Amount);
}
