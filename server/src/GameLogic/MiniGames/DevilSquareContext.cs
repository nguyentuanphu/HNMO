// <copyright file="DevilSquareContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Collections.Concurrent;
using System.Threading;
using Nito.Disposables.Internals;

/// <summary>
/// The context of a devil square game.
/// </summary>
public sealed class DevilSquareContext : MiniGameContext
{
    private readonly ConcurrentDictionary<string, PlayerGameState> _gameStates = new();

    private Player? _winner;
    private IReadOnlyCollection<(string Name, int Score, int BonusExp, int BonusMoney)>? _highScoreTable;

    /// <summary>
    /// Initializes a new instance of the <see cref="DevilSquareContext"/> class.
    /// </summary>
    /// <param name="key">The key of this context.</param>
    /// <param name="definition">The definition of the mini game.</param>
    /// <param name="gameContext">The game context, to which this game belongs.</param>
    /// <param name="mapInitializer">The map initializer, which is used when the event starts.</param>
    public DevilSquareContext(MiniGameMapKey key, MiniGameDefinition definition, IGameContext gameContext, IMapInitializer mapInitializer)
        : base(key, definition, gameContext, mapInitializer)
    {
    }

    /// <inheritdoc />
    protected override Player? Winner => this._winner;

    /// <inheritdoc />
    protected override void OnMonsterDied(object? sender, DeathInformation e)
    {
        base.OnMonsterDied(sender, e);

        if (this._gameStates.TryGetValue(e.KillerName, out var state))
        {
            state.AddScore(this.Definition.GameLevel);

            // todo add money? -> in the original servers, in DS drops no money!
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnGameStartAsync(ICollection<Player> players)
    {
        foreach (var player in players)
        {
            this._gameStates.TryAdd(player.Name, new PlayerGameState(player));
        }

        await base.OnGameStartAsync(players).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask GameEndedAsync(ICollection<Player> finishers)
    {
        var sortedFinishers = finishers
            .Select(this.GetGameStateOfFinisher)
            .WhereNotNull()
            .OrderByDescending(state => state.Score)
            .ToList();

        var scoreList = new List<(string Name, int Score, int BonusExp, int BonusMoney)>();
        this._winner = sortedFinishers.FirstOrDefault()?.Player;
        int rank = 0;
        foreach (var state in sortedFinishers)
        {
            rank++;
            state.Rank = rank;
            var (bonusScore, givenMoney, givenExperience) = await this.GiveRewardsAndGetBonusScoreAsync(state.Player, rank).ConfigureAwait(false);
            state.AddScore(bonusScore);
            scoreList.Add((
                state.Player.Name,
                state.Score,
                givenExperience,
                givenMoney));
        }

        this._highScoreTable = scoreList.AsReadOnly();

        var rankedFinishers = sortedFinishers.Select(state => state.Player).Where(p => p.Account?.IsBot != true).ToList();
        ICollection<Player> winners = this._winner is { } winner && winner.Account?.IsBot != true ? [winner] : [];
        await this.GrantExtraPrizeAsync(
            winners,
            rankedFinishers,
            hasSeparateWinner: true,
            reasonEn: $"Devil Square {this.Definition.GameLevel}",
            reasonVi: $"Quảng Trường Quỷ {this.Definition.GameLevel}").ConfigureAwait(false);

        await this.SaveRankingAsync(sortedFinishers
            .Where(state => state.Player.Account?.IsBot != true)
            .Select(state => (state.Rank, state.Player.SelectedCharacter!, state.Score))).ConfigureAwait(false);
        await base.GameEndedAsync(finishers).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask ShowScoreAsync(Player player)
    {
        if (this._highScoreTable is { } table
            && this._gameStates.TryGetValue(player.Name, out var state))
        {
            await player.InvokeViewPlugInAsync<IMiniGameScoreTableViewPlugin>(p => p.ShowScoreTableAsync((byte)state.Rank, table)).ConfigureAwait(false);
        }
    }

    private PlayerGameState? GetGameStateOfFinisher(Player finisher)
    {
        if (!this._gameStates.TryGetValue(finisher.Name, out var state))
        {
            return null;
        }

        // The score is kept by the character name, so it's kept when the player rejoined the game
        // after it lost its connection. The rewards must be given to its current player object, though.
        state.Player = finisher;
        return state;
    }

    private sealed class PlayerGameState
    {
        private int _score;

        public PlayerGameState(Player player)
        {
            if (player.SelectedCharacter?.CharacterClass is null)
            {
                throw new InvalidOperationException($"The player '{player}' is in the wrong state");
            }

            this.Player = player;
        }

        /// <summary>
        /// Gets or sets the player of the character. It's replaced by the new player
        /// object of the same character, when it rejoined the game after it lost its connection.
        /// </summary>
        public Player Player { get; set; }

        public int Score => this._score;

        public int Rank { get; set; }

        public void AddScore(int value)
        {
            Interlocked.Add(ref this._score, value);
        }
    }
}