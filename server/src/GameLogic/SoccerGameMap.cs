// <copyright file="SoccerGameMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;

/// <summary>
/// A game map with a battle soccer field, which requires a defined <see cref="GameMapDefinition.BattleZone"/>.
/// </summary>
/// <remarks>
/// A match whose players all left the map is cancelled, so that the field doesn't stay blocked.
/// </remarks>
public class SoccerGameMap : GameMap
{
    private GuildWarScore? _score;
    private SoccerBall? _ball;
    private CancellationTokenSource? _matchCts;

    /// <summary>
    /// Initializes a new instance of the <see cref="SoccerGameMap"/> class.
    /// </summary>
    /// <param name="mapDefinition">The map definition.</param>
    /// <param name="itemDropDuration">Duration of the item drop.</param>
    /// <param name="chunkSize">Size of the chunk.</param>
    public SoccerGameMap(GameMapDefinition mapDefinition, TimeSpan itemDropDuration, byte chunkSize)
        : base(mapDefinition, itemDropDuration, chunkSize)
    {
        this.ObjectAdded += this.OnObjectAddedAsync;
    }

    /// <summary>
    /// Gets a value indicating whether a battle in ongoing at this instance.
    /// </summary>
    public bool IsBattleOngoing { get; private set; }

    /// <summary>
    /// Gets or sets how long a match goes on without any of its players on the map, before it's cancelled.
    /// </summary>
    internal TimeSpan AbandonedTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets the interval in which the map checks if there are still players of the match.
    /// </summary>
    internal TimeSpan AbandonedCheckInterval { get; set; } = TimeSpan.FromSeconds(1);

    private SoccerBall Ball
    {
        get => this._ball ?? throw Error.NotInitializedProperty(this);
        set => this._ball = value;
    }

    /// <summary>
    /// Starts the battle.
    /// </summary>
    /// <param name="score">The score which will be updated.</param>
    public async ValueTask StartBattleAsync(GuildWarScore score)
    {
        this._score = score;
        this._score.PropertyChanged += this.OnScoreChanged;

        this.Ball.Initialize();
        await this.RespawnAsync(this.Ball).ConfigureAwait(false);
        this.Ball.Moved += this.OnSoccerBallMovedAsync;

        var matchCts = new CancellationTokenSource();
        this._matchCts = matchCts;
        var matchToken = matchCts.Token;
        _ = Task.Run(() => this.CancelWhenAbandonedAsync(score, matchToken), matchToken);
    }

    /// <summary>
    /// Initializes the battle.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Soccer Ball not found.
    /// or
    /// Goals not found.
    /// </exception>
    public void InitializeBattle()
    {
        if (this.Ball is null)
        {
            throw new InvalidOperationException("Soccer Ball not found.");
        }

        if (this.Definition.BattleZone?.LeftGoal is null || this.Definition.BattleZone?.RightGoal is null)
        {
            throw new InvalidOperationException("Goals not found.");
        }

        this.IsBattleOngoing = true;
    }

    /// <summary>
    /// Watches the players of the match, and cancels it when none of them is on the map anymore.
    /// </summary>
    /// <param name="score">The score of the match.</param>
    /// <param name="cancellationToken">The cancellation token, which is cancelled when the match is over.</param>
    private async Task CancelWhenAbandonedAsync(GuildWarScore score, CancellationToken cancellationToken)
    {
        try
        {
            var lastSeenParticipant = Stopwatch.StartNew();
            using var timer = new PeriodicTimer(this.AbandonedCheckInterval);
            while (!score.HasEnded && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (this.GetPlayers().Any(p => p.GuildWarContext?.Score == score))
                {
                    lastSeenParticipant.Restart();
                }
                else if (lastSeenParticipant.Elapsed >= this.AbandonedTimeout)
                {
                    score.Cancel();
                }
                else
                {
                    // Nobody of the match is on the map, but the timeout is not reached yet: keep waiting.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The match is over.
        }
        catch (Exception ex)
        {
            Trace.TraceError($"SoccerGameMap check for an abandoned battle failed: {ex}");
        }
    }

    private async ValueTask FinalizeBattleAsync()
    {
        if (Interlocked.Exchange(ref this._matchCts, null) is { } matchCts)
        {
            await matchCts.CancelAsync().ConfigureAwait(false);
            matchCts.Dispose();
        }

        if (this._score is { } finishedScore)
        {
            finishedScore.PropertyChanged -= this.OnScoreChanged;
        }

        this._score = null;
        this.Ball.Moved -= this.OnSoccerBallMovedAsync;
        this.Ball.Initialize();
        await this.RespawnAsync(this.Ball).ConfigureAwait(false);

        this.IsBattleOngoing = false;
    }

    private async ValueTask OnSoccerBallMovedAsync((Point From, Point To) e)
    {
        if (this._score is not { } score)
        {
            return;
        }

        if (!e.From.IsWithinBoundsOf(this.Definition.BattleZone!.LeftGoal!)
            && e.To.IsWithinBoundsOf(this.Definition.BattleZone.LeftGoal!))
        {
            score.IncreaseSecondGuildScore(20);
            this.Ball.Initialize();
            await this.RespawnAsync(this.Ball).ConfigureAwait(false);
        }
        else if (!e.From.IsWithinBoundsOf(this.Definition.BattleZone.RightGoal!)
                 && e.To.IsWithinBoundsOf(this.Definition.BattleZone.RightGoal!))
        {
            score.IncreaseFirstGuildScore(20);
            this.Ball.Initialize();
            await this.RespawnAsync(this.Ball).ConfigureAwait(false);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void OnScoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        try
        {
            if (e.PropertyName == nameof(this._score.HasEnded))
            {
                await this.FinalizeBattleAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Trace.TraceError($"SoccerGameMap finalize battle failed: {ex}");
        }
    }

    private async ValueTask OnObjectAddedAsync((GameMap Map, ILocateable Object) e)
    {
        if (e.Object is SoccerBall soccerBall)
        {
            this.Ball = soccerBall;
        }
    }
}