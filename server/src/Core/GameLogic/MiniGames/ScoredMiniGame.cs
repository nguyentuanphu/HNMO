// <copyright file="ScoredMiniGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic.NPC;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>A mini game which counts points and has a ranking.</summary>
/// <param name="definition">What it is.</param>
/// <param name="gameContext">The running game.</param>
/// <remarks>
/// The points belong to the name of the character. So whoever loses the connection and comes back still has them.
/// Unconfirmed: with the same points, whoever has entered first comes first.
/// </remarks>
public abstract class ScoredMiniGame(MiniGameDefinition definition, GameContext gameContext) : HostedMiniGame(definition, gameContext)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _points = [];
    private readonly HashSet<MonsterDefinition> _kills = [];

    /// <summary>Gets the identifier of this game in the stored rankings.</summary>
    public Guid InstanceId { get; } = GuidV7.NewGuid();

    /// <summary>Gets the points of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The points.</returns>
    public int GetPoints(Player player)
    {
        lock (this._lock)
        {
            return this._points.GetValueOrDefault(player.Name);
        }
    }

    /// <summary>Gives a player points.</summary>
    /// <param name="player">The player.</param>
    /// <param name="points">The points.</param>
    protected void AddPoints(Player player, int points)
    {
        lock (this._lock)
        {
            this._points[player.Name] = this._points.GetValueOrDefault(player.Name) + points;
        }
    }

    /// <summary>Shows the result.</summary>
    /// <param name="scores">The players, the best one first.</param>
    protected abstract void ShowScores(IReadOnlyList<MiniGameScore> scores);

    /// <summary>Is called when a player, or a helper of a player, has killed a monster of the game.</summary>
    /// <param name="player">The player.</param>
    /// <param name="monster">The monster.</param>
    protected virtual void OnMonsterKilled(Player player, AttackableNpcBase monster)
    {
    }

    /// <inheritdoc />
    protected override ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        if (killed is AttackableNpcBase { Kind: not CombatantKind.SummonedMonster } monster)
        {
            lock (this._lock)
            {
                this._kills.Add(monster.Definition);
            }

            if ((death.Killer as Player ?? death.Killer.Owner as Player) is { } player && player.CurrentMiniGame == this)
            {
                this.OnMonsterKilled(player, monster);
            }
        }

        return default;
    }

    /// <inheritdoc />
    protected override async ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        MiniGameRewards rewards;
        lock (this._lock)
        {
            rewards = new(this, this.GameContext, this.Winner, this.RemainingTime, this._kills.ToHashSet());
        }

        var scores = new List<MiniGameScore>();
        foreach (var player in finishers.OrderByDescending(this.GetPoints))
        {
            scores.Add(await rewards.GiveAsync(player, scores.Count + 1, this.GetPoints(player)).ConfigureAwait(false));
        }

        this.ShowScores(scores);
        if (this.Definition.SaveRankingStatistics)
        {
            try
            {
                await this.SaveAsync(scores).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // A failed ranking save must never affect already-given prizes or subsequent hooks.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                this.GameContext.LoggerFactory.CreateLogger(this.GetType()).LogError(ex, "Saving the ranking for {Game} ({InstanceId}) failed.", this.Definition.Name, this.InstanceId);
            }
        }
    }

    /// <summary>Saves the ranking.</summary>
    /// <remarks>Unconfirmed: in a context of its own, so that nobody has to wait for the next save of a player.</remarks>
    private async ValueTask SaveAsync(IReadOnlyList<MiniGameScore> scores)
    {
        using var context = this.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(MiniGameRankingEntry), false, this.GameContext.Configuration);

        // The definition of the running game would bring its whole configuration with it, which can't be stored here.
        var definition = await context.GetByIdAsync<MiniGameDefinition>(this.Definition.GetId()).ConfigureAwait(false);
        var now = this.GameContext.Clock.UtcNow;
        foreach (var score in scores)
        {
            if (score.Player.SelectedCharacter is not { } character || await context.GetByIdAsync<Character>(character.Id).ConfigureAwait(false) is not { } stored)
            {
                continue;
            }

            var entry = context.CreateNew<MiniGameRankingEntry>();
            entry.GameInstanceId = this.InstanceId;
            entry.Timestamp = now;
            entry.Rank = score.Rank;
            entry.Score = score.Score;
            entry.Character = stored;
            entry.MiniGame = definition;
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
