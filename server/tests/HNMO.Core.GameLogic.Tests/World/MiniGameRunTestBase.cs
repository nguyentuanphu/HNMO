// <copyright file="MiniGameRunTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Base class for the tests in which a whole mini game runs.</summary>
internal abstract class MiniGameRunTestBase : GameContextTestBase
{
    /// <summary>A minute in milliseconds.</summary>
    protected const double Minute = 60_000;

    /// <summary>Gets the map of the mini games.</summary>
    protected Model.GameMapDefinition EventMap { get; private set; } = null!;

    /// <summary>Makes the map, and the way back from it.</summary>
    [SetUp]
    public void SetUpMap()
    {
        this.EventMap = Map(11);
        this.EventMap.SafezoneMap = this.World.SecondMap.Definition;
        this.World.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.World.SecondMap.Definition, X1 = 20, X2 = 20, Y1 = 30, Y2 = 30, IsSpawnGate = true });
    }

    /// <summary>Kills something.</summary>
    protected static async Task KillAsync(AttackableNpcBase target, Player player)
        => await target.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), player).ConfigureAwait(false);

    /// <summary>Gets the numbers of everybody who is on the map, except the players.</summary>
    protected static int[] Numbers(MiniGameContext game) => [.. game.Map.GetObjects().OfType<NonPlayerCharacter>().Select(x => (int)x.Definition.Number).Order()];

    /// <summary>Lets monsters appear on the map.</summary>
    protected void Spawn(short number, SpawnTrigger trigger, byte wave = 0, short quantity = 1)
    {
        var definition = Npc(number);
        definition.ObjectKind = NpcObjectKind.Monster;
        definition.RespawnDelay = TimeSpan.FromSeconds(5);
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea
        {
            Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = definition, X1 = 60, X2 = 80, Y1 = 60, Y2 = 80, Quantity = quantity, SpawnTrigger = trigger, WaveNumber = wave,
        });
    }

    /// <summary>Makes a mini game.</summary>
    protected Model.MiniGameDefinition Define(MiniGameType type, Action<Model.MiniGameDefinition>? change = null)
    {
        var result = new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Castle",
            Type = type,
            GameLevel = 1,
            MapCreationPolicy = MiniGameMapCreationPolicy.OnePerPlayer,
            MaximumPlayerCount = 10,
            MaximumCharacterLevel = 400,
            MaximumSpecialCharacterLevel = 400,
            EnterDuration = TimeSpan.FromMinutes(1),
            GameDuration = TimeSpan.FromMinutes(20),
            Entrance = new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, X1 = 10, X2 = 10, Y1 = 12, Y2 = 12 },
        };
        change?.Invoke(result);
        return result;
    }

    /// <summary>Lets a player join.</summary>
    protected async Task<(Player Player, PlayerViews Views, HostedMiniGame Game)> JoinAsync(MiniGameDefinition definition, string name = "Tester")
    {
        var player = await this.EnterAsync(name).ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        var game = (HostedMiniGame)(await this.Game.MiniGames.GetOrCreateAsync(definition, player).ConfigureAwait(false))!;
        Assert.That(await game.TryEnterAsync(player).ConfigureAwait(false), Is.EqualTo(GameLogic.PlayerActions.MiniGames.EnterResult.Success));
        Assert.That(await player.WarpToAsync(definition.Entrance!).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(game.Map));
        await this.UntilWaitingAsync(Math.Min(Minute, definition.EnterDuration.TotalMilliseconds < 30_000 ? 30_000 : definition.EnterDuration.TotalMilliseconds)).ConfigureAwait(false);
        views.TakeLog();
        return (player, views, game);
    }

    /// <summary>Lets a player join, and the game begin.</summary>
    protected async Task<(Player Player, PlayerViews Views, HostedMiniGame Game)> PlayAsync(MiniGameDefinition definition)
    {
        var result = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.BeginAsync(result.Game).ConfigureAwait(false);
        return result;
    }

    /// <summary>Lets the game begin.</summary>
    protected async Task BeginAsync(HostedMiniGame game, double duration = 20 * Minute)
    {
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(duration).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
    }

    /// <summary>Lets the time pass for which the game waits.</summary>
    protected async Task PassAsync(double milliseconds)
    {
        await this.UntilWaitingAsync(milliseconds).ConfigureAwait(false);
        this.World.Clock.Advance(milliseconds);
    }

    /// <summary>Waits until the game waits for a time.</summary>
    protected Task UntilWaitingAsync(double milliseconds) => this.UntilAsync(() => this.World.Clock.IsWaiting(milliseconds), $"the game waits for {milliseconds}");

    /// <summary>Waits until something has happened.</summary>
    protected async Task UntilAsync(Func<bool> condition, [CallerArgumentExpression(nameof(condition))] string? what = null)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (!condition())
        {
            Assert.That(limit.IsCancellationRequested, Is.False, $"It didn't happen: {what}. Errors: " + string.Join(", ", this.World.Logger.Errors));
            await Task.Delay(5).ConfigureAwait(false);
        }
    }
}
