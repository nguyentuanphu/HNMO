// <copyright file="EventTestHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.MiniGames;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Helper functions to drive events without waiting for their real timers.
/// </summary>
internal static class EventTestHelper
{
    /// <summary>
    /// Sets the state of a mini game.
    /// </summary>
    /// <param name="context">The mini game.</param>
    /// <param name="state">The state.</param>
    public static ValueTask SetStateAsync(MiniGameContext context, MiniGameState state)
        => GetField<MiniGamePlayerRegistry>(context, "_players").SetStateAsync(state);

    /// <summary>
    /// Gets the value of a private field.
    /// </summary>
    /// <typeparam name="T">The type of the field.</typeparam>
    /// <param name="target">The object.</param>
    /// <param name="name">The name of the field.</param>
    /// <returns>The value.</returns>
    public static T GetField<T>(object target, string name)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } field)
            {
                return (T)field.GetValue(target)!;
            }
        }

        throw new MissingFieldException(target.GetType().Name, name);
    }

    /// <summary>
    /// Calls a method which isn't public, and waits for its end.
    /// </summary>
    /// <param name="target">The object.</param>
    /// <param name="name">The name of the method.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The result, if the method has one which isn't a task.</returns>
    public static async ValueTask<object?> CallAsync(object target, string name, params object?[] arguments)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is not { } method)
            {
                continue;
            }

            var result = method.Invoke(target, arguments);
            switch (result)
            {
                case Task task:
                    await task.ConfigureAwait(false);
                    return null;
                case ValueTask valueTask:
                    await valueTask.ConfigureAwait(false);
                    return null;
                default:
                    return result;
            }
        }

        throw new MissingMethodException(target.GetType().Name, name);
    }

    /// <summary>
    /// Creates a map with a gate as its entrance and adds it to the configuration.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="number">The number of the map.</param>
    /// <returns>The map.</returns>
    public static BasicModel.GameMapDefinition AddMap(GameConfiguration configuration, short number)
    {
        var map = new BasicModel.GameMapDefinition { Number = number, TerrainData = new byte[ushort.MaxValue + 3] };
        map.ExitGates.Add(new BasicModel.ExitGate { Map = map, IsSpawnGate = true, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 });
        configuration.Maps.Add(map);
        return map;
    }

    /// <summary>
    /// Adds the spawn of a monster to a map.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="monsterNumber">The number of the monster.</param>
    /// <param name="waveNumber">The number of the wave.</param>
    public static void AddWaveSpawn(BasicModel.GameMapDefinition map, short monsterNumber, byte waveNumber)
    {
        var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = monsterNumber, ObjectKind = NpcObjectKind.Monster, IsActive = true };
        monster.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = HNMO.GameLogic.Attributes.Stats.MaximumHealth, Value = 1000 });
        monster.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = HNMO.GameLogic.Attributes.Stats.Level, Value = 10 });
        map.MonsterSpawns.Add(new BasicModel.MonsterSpawnArea
        {
            Id = Guid.NewGuid(),
            GameMap = map,
            MonsterDefinition = monster,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.OnceAtWaveStart,
            WaveNumber = waveNumber,
            X1 = 110,
            X2 = 110,
            Y1 = 110,
            Y2 = 110,
        });
    }

    /// <summary>
    /// Lets a new player enter the mini game like the server does it.
    /// </summary>
    /// <param name="context">The mini game.</param>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The player.</returns>
    public static async ValueTask<Player> EnterAsync(MiniGameContext context, IGameContext gameContext)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;
        Assert.That(await context.TryEnterAsync(player).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        await player.WarpToAsync(context.Definition.Entrance!).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        return player;
    }
}
