// <copyright file="MiniGameManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Diagnostics.Metrics;
using System.Threading;
using HNMO.DataModel.Configuration;
using Microsoft.Extensions.Logging;

/// <summary>Makes the running mini games and keeps them until they end.</summary>
/// <param name="gameContext">The running game.</param>
/// <param name="random">The random source of the games; by default the static one.</param>
public class MiniGameManager(GameContext gameContext, IRandomizer? random = null) : IMiniGameManager, IAsyncDisposable
{
    private static readonly Meter Meter = new(GameContext.MeterName);
    private static readonly UpDownCounter<int> Count = Meter.CreateUpDownCounter<int>("MiniGameCount");

    private readonly Lock _lock = new();
    private readonly Dictionary<MiniGameMapKey, MiniGameContext> _games = [];
    private readonly ILogger _logger = gameContext.LoggerFactory.CreateLogger<MiniGameManager>();
    private bool _isDisposed;

    /// <inheritdoc />
    public event EventHandler<GameMap>? GameMapCreated;

    /// <inheritdoc />
    public event EventHandler<GameMap>? GameMapRemoved;

    /// <inheritdoc />
    public IReadOnlyList<GameMap> Maps => [.. this.Games.Select(x => x.Map)];

    private IReadOnlyList<MiniGameContext> Games
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._games.Values.Where(x => x.State != MiniGameState.Disposed)];
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: a game which has ended, but whose players are still there, isn't replaced.</remarks>
    public async ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player? requester)
    {
        if (MiniGameMapKey.Create(miniGameDefinition, requester) is not { } key)
        {
            this._logger.LogError("The mini game {Type} {Level} has no entrance.", miniGameDefinition.Type, miniGameDefinition.GameLevel);
            return null;
        }

        MiniGameContext game;
        lock (this._lock)
        {
            if (this._isDisposed)
            {
                return null;
            }

            if (this._games.TryGetValue(key, out var existing))
            {
                if (existing.State != MiniGameState.Disposed)
                {
                    return existing;
                }

                Count.Add(-1);
            }

            game = this.CreateGame(miniGameDefinition);
            this._games[key] = game;
            Count.Add(1);
        }

        this.GameMapCreated?.Invoke(this, game.Map);
        await gameContext.MapInitializer.InitializeAsync(game.Map).ConfigureAwait(false);
        (game as HostedMiniGame)?.Start();
        return game;
    }

    /// <inheritdoc />
    public MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester)
    {
        if (MiniGameMapKey.Create(miniGameDefinition, requester) is not { } key)
        {
            return null;
        }

        lock (this._lock)
        {
            return this._games.GetValueOrDefault(key) is { State: not MiniGameState.Disposed } game ? game : null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<MiniGameContext> GetRunningMiniGames(MiniGameType miniGameType) => [.. this.Games.Where(x => x.Definition.Type == miniGameType)];

    /// <inheritdoc />
    public async ValueTask<bool> TryRejoinAsync(Player player)
    {
        foreach (var game in this.Games)
        {
            if (await game.TryRejoinAsync(player).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async ValueTask RemoveAsync(MiniGameContext miniGame)
    {
        await miniGame.DisposeAsync().ConfigureAwait(false);
        lock (this._lock)
        {
            // Another one can already have taken its place.
            if (this._games.FirstOrDefault(x => x.Value == miniGame).Key is { } key)
            {
                this._games.Remove(key);
                Count.Add(-1);
            }
        }

        this.GameMapRemoved?.Invoke(this, miniGame.Map);
    }

    /// <summary>Ends all running games at once.</summary>
    /// <returns>The task.</returns>
    public async ValueTask DisposeAsync()
    {
        lock (this._lock)
        {
            this._isDisposed = true;
        }

        await Task.WhenAll(this.Games.Select(x => x is HostedMiniGame game ? game.StopAsync() : this.RemoveAsync(x).AsTask())).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Makes the game which fits to the type.</summary>
    /// <param name="definition">The mini game.</param>
    /// <returns>The game.</returns>
    /// <remarks>Missing: what is special in the other types.</remarks>
    protected virtual MiniGameContext CreateGame(MiniGameDefinition definition) => definition.Type switch
    {
        MiniGameType.BloodCastle => new BloodCastleGame(definition, gameContext),
        MiniGameType.ChaosCastle => new ChaosCastleGame(definition, gameContext, random),
        MiniGameType.DevilSquare => new DevilSquareGame(definition, gameContext),
        MiniGameType.Doppelganger => new DoppelgangerGame(definition, gameContext, random),
        MiniGameType.IllusionTemple => new IllusionTempleGame(definition, gameContext, random),
        MiniGameType.Kanturu => KanturuGame.Create(definition, gameContext),
        MiniGameType.ImperialGuardian => new ImperialGuardianGame(definition, gameContext, random),
        _ => new HostedMiniGame(definition, gameContext),
    };
}
