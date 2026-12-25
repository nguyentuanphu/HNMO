// <copyright file="GameContextTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Makes a running game for each test, and ends it.</summary>
internal abstract class GameContextTestBase
{
    protected static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>Gets the world whose configuration the game uses.</summary>
    protected PlayerWorld World { get; private set; } = null!;

    /// <summary>Gets the game.</summary>
    protected GameContext Game { get; set; } = null!;

    /// <summary>Makes a game.</summary>
    [SetUp]
    public void SetUp()
    {
        this.World = new();
        this.World.Configuration.MaximumLevel = 400;
        this.World.Configuration.MaximumMasterLevel = 200;
        this.Game = this.Create();
    }

    /// <summary>Ends it.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync() => await this.Game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);

    protected static Model.MonsterDefinition Npc(short number, params (AttributeDefinition Attribute, float Value)[] values)
    {
        var result = (Model.MonsterDefinition)MonsterAttributeTests.CreateDefinition([(Stats.MaximumHealth, 100), .. values]);
        (result.Number, result.MoveDelay, result.AttackDelay, result.RespawnDelay) = (number, TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    protected static Model.GameMapDefinition Map(short number, int discriminator = 0) => new()
    {
        Id = Guid.NewGuid(), Number = number, Discriminator = discriminator, TerrainData = new byte[3 + (256 * 256)], ExpMultiplier = 1,
    };

    protected GameContext Create(IMapInitializer? maps = null, RealmKind realm = RealmKind.SeasonSix)
        => maps is null
            ? new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, realm, this.World.Clock)
            : new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, realm, this.World.Clock) { MapInitializer = maps };

    protected async Task<Player> EnterAsync(string name = "Tester")
    {
        var views = new PlayerViews();
        var player = new Player(this.Game, views);
        views.Player = player;
        await this.EnterAsync(player, name).ConfigureAwait(false);
        return player;
    }

    protected async Task EnterAsync(Player player, string name)
    {
        Assert.That(this.Game.TryAddPlayer(player), Is.True);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "login" };
        var character = this.World.Character();
        character.Name = name;
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
    }

    protected async Task PassAsync(int milliseconds, int steps = 10)
    {
        for (var i = 0; i < steps; i++)
        {
            this.World.Clock.Advance(milliseconds / (double)steps);
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    protected sealed class Maps : IMapInitializer
    {
        private int _count;

        public int Count => this._count;

        public Func<GameMap, ValueTask> Work { get; set; } = _ => default;

        public GameMap CreateMap(GameMapDefinition definition)
        {
            Interlocked.Increment(ref this._count);
            return new(definition);
        }

        public ValueTask InitializeAsync(GameMap map) => this.Work(map);

        public ValueTask InitializeNpcsOnEventStartAsync(GameMap map, IEventStateProvider eventState) => default;

        public ValueTask InitializeNpcsOnWaveStartAsync(GameMap map, IEventStateProvider eventState, byte waveNumber) => default;

        public ValueTask InitializeSpawnAsync(GameMap map, MonsterSpawnArea spawnArea, IEventStateProvider? eventState, Action<NonPlayerCharacter>? prepare = null, Func<Monster, INpcIntelligence>? intelligence = null) => default;

        public ValueTask InitializeMonsterAsync(GameMap map, MonsterSpawnArea spawnArea, IEventStateProvider eventState, Func<Monster, INpcIntelligence>? intelligence, Action<Monster> prepare) => default;
    }
}
