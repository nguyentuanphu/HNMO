// <copyright file="BotMiniGameTactics.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Decides what a bot does in a mini game.</summary>
/// <remarks>
/// Unconfirmed: in Blood Castle a bot kills the nearest monsters until the gate or the statue is next, takes the weapon and brings it to the
/// archangel. In Devil Square it goes to the largest pack. In Chaos Castle it fights against the nearest of the monsters and players.
/// </remarks>
public static class BotMiniGameTactics
{
    /// <summary>Decides what a bot does next.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="game">The game in which it is.</param>
    /// <param name="range">How many tiles away it hunts.</param>
    /// <param name="isAvoided">Determines whether something couldn't be reached before.</param>
    /// <returns>The plan.</returns>
    public static BotMiniGamePlan Decide(BotPlayer bot, MiniGameContext game, int range, Func<ILocateable, bool> isAvoided)
    {
        if (!game.IsEventRunning || bot.CurrentMap is not { } map)
        {
            return new();
        }

        var objects = map.GetObjects();
        if (game is BloodCastleGame && FindWeaponStep(bot, game, objects, isAvoided) is { } step)
        {
            return step;
        }

        var targets = objects.OfType<AttackableNpcBase>().Where(x => SkillUse.CanAttack(bot, x, byte.MaxValue) && !isAvoided(x)).ToList();
        var monsters = targets.OfType<Monster>().Where(x => x.Definition.ObjectKind == NpcObjectKind.Monster).ToList();
        if (game is BloodCastleGame castle && FindObstacle(bot, castle, targets, monsters.Count > 0) is { } obstacle)
        {
            return new(GetPlace(bot, obstacle, range), obstacle, obstacle);
        }

        if (game is ChaosCastleGame
            && Nearest(bot, objects.OfType<Player>().Where(x => BotPvpRules.IsLegalPvpTarget(bot, x) && SkillUse.CanAttack(bot, x, byte.MaxValue) && !isAvoided(x))) is { } opponent
            && !(Nearest(bot, monsters) is { } other && GetDistance(bot, other) < GetDistance(bot, opponent)))
        {
            return new(GetPlace(bot, opponent, range), opponent, opponent);
        }

        return FindHunt(bot, monsters, range, game is DevilSquareGame);
    }

    /// <summary>Takes the weapon of the archangel, or brings it back.</summary>
    private static BotMiniGamePlan? FindWeaponStep(BotPlayer bot, MiniGameContext game, IReadOnlyList<ILocateable> objects, Func<ILocateable, bool> isAvoided)
    {
        if (bot.Inventory?.Items.Any(game.IsQuestItem) is true)
        {
            return objects.OfType<NonPlayerCharacter>().FirstOrDefault(x => x.Definition.Number == BloodCastleGame.ArchangelNumber) is { } archangel ? new(archangel.Position, null, archangel, archangel) : null;
        }

        return Nearest(bot, objects.OfType<DroppedItem>().Where(x => game.IsQuestItem(x.Item) && !isAvoided(x))) is { } weapon ? new(weapon.Position, null, weapon) : null;
    }

    /// <summary>Finds the gate or the statue, if it's next.</summary>
    private static AttackableNpcBase? FindObstacle(BotPlayer bot, BloodCastleGame castle, List<AttackableNpcBase> targets, bool hasMonsters)
    {
        var obstacles = targets.Where(x => x is not Monster);
        return castle.NextChange switch
        {
            { Target: KillTarget.Specific, TargetDefinition: { } kind } => Nearest(bot, targets.Where(x => x.Definition == kind)),
            not null when hasMonsters => null,
            _ => Nearest(bot, obstacles),
        };
    }

    /// <summary>Finds another place to hunt if there are no monsters left around the last one.</summary>
    private static BotMiniGamePlan FindHunt(BotPlayer bot, List<Monster> monsters, int range, bool isLargest)
    {
        if (monsters.Find(x => MovementHandler.GetDistance(bot.HuntingOrigin, x.Position) <= range) is { } near)
        {
            return MovementHandler.GetDistance(bot.Position, bot.HuntingOrigin) > 2 * range ? new(bot.HuntingOrigin, null, near) : new();
        }

        if (monsters.Count == 0)
        {
            return new();
        }

        var next = monsters
            .OrderByDescending(x => isLargest ? monsters.Count(other => MovementHandler.GetDistance(x.Position, other.Position) <= range) : 0)
            .ThenBy(x => GetDistance(bot, x))
            .First();
        return new(next.Position, null, next);
    }

    private static Point? GetPlace(BotPlayer bot, ILocateable target, int range) => GetDistance(bot, target) > range ? target.Position : null;

    private static T? Nearest<T>(BotPlayer bot, IEnumerable<T> objects)
        where T : class, ILocateable
        => objects.MinBy(x => GetDistance(bot, x));

    private static int GetDistance(BotPlayer bot, ILocateable target) => MovementHandler.GetDistance(bot.Position, target.Position);
}
