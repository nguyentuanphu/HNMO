// <copyright file="KalimaGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;

/// <summary>Stands in for the part of HNMO which opens the gates to Kalima.</summary>
/// <remarks>
/// Unconfirmed: the order of the reasons why it stays closed, that only the map of a mini game counts as an event map, and that the
/// place of the gate and the one of the player may both not be in a safe zone.
/// </remarks>
public static class KalimaGate
{
    private const int NumberBeforeFirstGate = 151;
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);
    private static readonly short[] KalimaMapNumbers = [24, 25, 26, 27, 28, 29, 36];

    /// <summary>Determines whether a map is one of Kalima.</summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns><c>true</c> if so.</returns>
    public static bool IsKalimaMap(int mapNumber) => KalimaMapNumbers.Any(x => x == mapNumber);

    /// <summary>Opens a gate for a player and the own party. If that isn't possible the player is told why.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kalimaLevel">The level of Kalima, from 1 to 7.</param>
    /// <param name="target">Where the gate stands.</param>
    /// <returns><c>true</c> if it's open.</returns>
    public static async ValueTask<bool> TryOpenAsync(Player player, int kalimaLevel, Point target)
    {
        if (player.CurrentMap is not { } map)
        {
            return false;
        }

        if (FindRefusal(player, map, kalimaLevel, target) is { } refusal)
        {
            player.ShowMessage(refusal);
            return false;
        }

        if (player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == NumberBeforeFirstGate + kalimaLevel) is not { } definition)
        {
            player.ShowMessage(() => PlayerMessage.UndefinedGateNpc);
            return false;
        }

        if (FindMap(player, kalimaLevel) is not { } kalima
            || (kalima.ExitGates.FirstOrDefault(x => x.IsSpawnGate) ?? kalima.ExitGates.FirstOrDefault()) is not { } entrance)
        {
            player.ShowMessage(() => PlayerMessage.KalimaEntranceNotFound);
            return false;
        }

        var area = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = target.X, X2 = target.X, Y1 = target.Y, Y2 = target.Y, Quantity = 1 };
        return await new GateNpc(area, definition, map, player, entrance, Duration) { Position = target }.OpenAsync().ConfigureAwait(false);
    }

    private static GameMapDefinition? FindMap(Player player, int level)
        => player.GameContext.Configuration.Maps.FirstOrDefault(x => x.Number == KalimaMapNumbers[level - 1] && x.Discriminator == 0);

    /// <remarks>HNMO has the lowest levels in the settings of the ticket for Kalima. Here the requirements of the maps stand in for them.</remarks>
    private static Func<string>? FindRefusal(Player player, GameMap map, int level, Point target)
    {
        if (level < 1 || level > KalimaMapNumbers.Length)
        {
            return () => PlayerMessage.InvalidLostMap;
        }

        if (IsKalimaMap(map.Definition.Number))
        {
            return () => PlayerMessage.NoKalimaGateInKalima;
        }

        if (FindMap(player, level)?.TryGetRequirementError(player, out _) is true)
        {
            return () => PlayerMessage.LevelTooLowToEnterMap;
        }

        if (player.CurrentMiniGame is not null)
        {
            return () => PlayerMessage.NoKalimaGateOnEventMap;
        }

        return map.Terrain.IsSafe(player.Position) || map.Terrain.IsSafe(target) ? () => PlayerMessage.NoKalimaGateInSafezone : null;
    }
}
