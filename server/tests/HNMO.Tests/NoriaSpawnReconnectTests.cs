// <copyright file="NoriaSpawnReconnectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Regression tests for i145: character spawn coordinates when reconnecting on Noria.
/// </summary>
[TestFixture]
public class NoriaSpawnReconnectTests
{
    private GameConfiguration _configuration = null!;
    private GameMapDefinition _noria = null!;
    private ExitGate _noriaSafeGate = null!;

    /// <summary>
    /// Initializes the Season 6 configuration and Noria map definition once.
    /// </summary>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(contextProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        this._noria = this._configuration.Maps.Single(m => m.Number == 3);
        this._noriaSafeGate = this._noria.ExitGates.First(g => g.IsSpawnGate);
    }

    /// <summary>
    /// Verifies that Noria [219, 132] is walkable outside safezone and [172, 111] is inside Noria's safezone spawn gate 27.
    /// </summary>
    [Test]
    public void NoriaTerrainAndSafezoneGate_MatchObservedCoordinates()
    {
        var terrain = new GameMapTerrain(this._noria);

        Assert.That(terrain.WalkMap[219, 132], Is.True);
        Assert.That(terrain.SafezoneMap[219, 132], Is.False);
        Assert.That(this._noriaSafeGate.X1, Is.LessThanOrEqualTo(172));
        Assert.That(this._noriaSafeGate.X2, Is.GreaterThanOrEqualTo(172));
        Assert.That(this._noriaSafeGate.Y1, Is.LessThanOrEqualTo(111));
        Assert.That(this._noriaSafeGate.Y2, Is.GreaterThanOrEqualTo(111));
    }

    /// <summary>
    /// Standing still at Noria [219, 132] preserves [219, 132] across disconnect and reconnect.
    /// </summary>
    [Test]
    public async Task StandingStillAt219_132_PreservesPositionOnReconnectAsync()
    {
        var (player, character) = await this.CreateNoriaPlayerAsync(219, 132).ConfigureAwait(false);

        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(character.PositionX, Is.EqualTo(219));
        Assert.That(character.PositionY, Is.EqualTo(132));

        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        Assert.That(character.PositionX, Is.EqualTo(219));
        Assert.That(character.PositionY, Is.EqualTo(132));
    }

    /// <summary>
    /// Dying at Noria [219, 132] and disconnecting before respawn finishes warps the character to safezone gate 27 (around [172, 111]).
    /// </summary>
    [Test]
    public async Task DeadAndDisconnectBeforeRespawn_WarpsToSafezoneGateAsync()
    {
        var (player, character) = await this.CreateNoriaPlayerAsync(219, 132).ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromSeconds(10);

        await player.KillInstantlyAsync().ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(character.PositionX, Is.InRange(this._noriaSafeGate.X1, this._noriaSafeGate.X2));
        Assert.That(character.PositionY, Is.InRange(this._noriaSafeGate.Y1, this._noriaSafeGate.Y2));
    }

    /// <summary>
    /// Reconnecting with a blocked saved cell recovers the character to Noria's safezone gate 27 (around [172, 111]).
    /// </summary>
    [Test]
    public async Task SavedCellBlocked_RecoversToSafezoneGateAsync()
    {
        var (player, character) = await this.CreateNoriaPlayerAsync(0, 0).ConfigureAwait(false);

        Assert.That(character.PositionX, Is.InRange(this._noriaSafeGate.X1, this._noriaSafeGate.X2));
        Assert.That(character.PositionY, Is.InRange(this._noriaSafeGate.Y1, this._noriaSafeGate.Y2));
        _ = player;
    }

    private async Task<(Player Player, Character Character)> CreateNoriaPlayerAsync(byte x, byte y)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            this._configuration,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(null, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        character.CurrentMap = this._noria;
        character.PositionX = x;
        character.PositionY = y;
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return (player, character);
    }
}
