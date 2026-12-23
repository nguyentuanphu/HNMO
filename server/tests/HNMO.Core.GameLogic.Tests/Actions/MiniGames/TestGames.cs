// <copyright file="TestGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;

/// <summary>Has one game for each kind of mini game, on its own map.</summary>
internal sealed class TestGames : IMiniGameManager
{
    public event EventHandler<GameMap>? GameMapCreated
    {
        add { }
        remove { }
    }

    public event EventHandler<GameMap>? GameMapRemoved
    {
        add { }
        remove { }
    }

    public IReadOnlyList<GameMap> Maps => [.. this.All.Values.Select(x => x.Map)];

    public Dictionary<MiniGameDefinition, TestGame> All { get; } = [];

    public bool IsBroken { get; set; }

    public int Requests { get; private set; }

    public Action? WhenRequested { get; set; }

    public static TestGame Make(MiniGameDefinition definition) => new(definition, new GameMap(definition.Entrance!.Map!));

    public ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player? requester)
    {
        this.Requests++;
        this.WhenRequested?.Invoke();
        if (this.IsBroken)
        {
            return default;
        }

        if (!this.All.TryGetValue(miniGameDefinition, out var game))
        {
            this.All.Add(miniGameDefinition, game = Make(miniGameDefinition));
        }

        return new(game);
    }

    public MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester) => this.All.GetValueOrDefault(miniGameDefinition);

    public IReadOnlyList<MiniGameContext> GetRunningMiniGames(MiniGameType miniGameType) => [.. this.All.Values.Where(x => x.Definition.Type == miniGameType)];

    public ValueTask<bool> TryRejoinAsync(Player player) => default;

    public ValueTask RemoveAsync(MiniGameContext miniGame) => default;
}
