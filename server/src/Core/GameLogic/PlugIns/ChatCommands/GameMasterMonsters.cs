// <copyright file="GameMasterMonsters.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;

/// <summary>Finds and makes monsters for a game master.</summary>
internal static class GameMasterMonsters
{
    private const int Distance = 3;

    /// <summary>Finds a kind of monster. If there is none, the game master is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="number">The number of the kind.</param>
    /// <returns>The kind; only one which exists in this realm.</returns>
    public static MonsterDefinition? FindKind(Player player, short number)
    {
        var result = player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == number && x.IsActive);
        if (result is null)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MonsterNotFoundByNumber, number));
        }

        return result;
    }

    /// <summary>Finds an NPC or a monster which a game master can see.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="player">The game master.</param>
    /// <param name="id">The number on the map.</param>
    /// <returns>The NPC or monster.</returns>
    public static T? FindInSight<T>(Player player, ushort id)
        where T : NonPlayerCharacter
        => player.CurrentMap?.GetObject(id) is T result && IsInSight(player, result) ? result : null;

    /// <summary>Finds a monster which a game master can see. If there is none, the game master is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="id">The number on the map.</param>
    /// <returns>The monster.</returns>
    public static Monster? FindMonster(Player player, ushort id)
    {
        var result = FindInSight<Monster>(player, id);
        if (result is null)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MonsterNotFoundById, id));
        }

        return result;
    }

    /// <summary>Determines whether a game master can see an NPC or a monster.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="npc">The NPC or monster on the same map.</param>
    /// <returns><c>true</c> if so.</returns>
    public static bool IsInSight(Player player, NonPlayerCharacter npc) => NpcAttack.IsInRange(player.Position, npc.Position, player.InfoRange);

    /// <summary>Lets monsters appear near a game master. They give experience and items like others, but don't come back after their death.</summary>
    /// <param name="player">The game master, who is told the numbers.</param>
    /// <param name="number">The number of the kind.</param>
    /// <param name="count">How many appear.</param>
    /// <param name="intelligence">Makes the behaviour; <c>null</c> for the usual one.</param>
    /// <returns>The task.</returns>
    public static async ValueTask CreateAsync(Player player, short number, int count, Func<Monster, INpcIntelligence>? intelligence = null)
    {
        if (FindKind(player, number) is not { } definition || player.CurrentMap is not { } map || player.GameContext is not GameContext context)
        {
            return;
        }

        var (x, y) = (player.Position.X, player.Position.Y);
        var area = new MonsterSpawnArea
        {
            MonsterDefinition = definition,
            GameMap = map.Definition,
            X1 = (byte)Math.Max(byte.MinValue, x - Distance),
            X2 = (byte)Math.Min(byte.MaxValue, x + Distance),
            Y1 = (byte)Math.Max(byte.MinValue, y - Distance),
            Y2 = (byte)Math.Min(byte.MaxValue, y + Distance),
            Quantity = (short)count,
            SpawnTrigger = SpawnTrigger.OnceAtEventStart,
        };
        var created = new List<NonPlayerCharacter>();
        await context.MapInitializer.InitializeSpawnAsync(map, area, null, created.Add, intelligence).ConfigureAwait(false);
        foreach (var npc in created)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MonsterCreatedByGameMaster, definition.Number, npc.Id));
        }
    }
}
