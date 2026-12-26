// <copyright file="BotCaution.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;

/// <summary>
/// What a bot learns from danger (see <see cref="BotConfiguration.CarefulFighting"/>): it steps back when it is nearly dead,
/// and it keeps away from the place and the map where monsters killed it repeatedly.
/// </summary>
/// <param name="timeProvider">The time the bot plans with; it runs faster in a test run.</param>
internal sealed class BotCaution(TimeProvider? timeProvider = null)
{
    /// <summary>The number of deaths near one place after which the bot avoids it.</summary>
    internal const int DeathsUntilPlaceIsAvoided = 2;

    /// <summary>The number of deaths on one map after which the bot avoids it.</summary>
    internal const int DeathsUntilMapIsAvoided = 3;

    /// <summary>How near two deaths are at the same place.</summary>
    internal const int PlaceRange = 20;

    /// <summary>The share of the health below which a bot steps back from monsters it can fight.</summary>
    internal const float NearlyDead = 0.25f;

    /// <summary>The same for a monster which is too strong for it.</summary>
    internal const float InDanger = 0.6f;

    /// <summary>How far a bot steps back.</summary>
    internal const int RetreatDistance = 8;

    /// <summary>How long the deaths count.</summary>
    internal static readonly TimeSpan DeathMemory = TimeSpan.FromMinutes(30);

    /// <summary>How long the map is avoided.</summary>
    internal static readonly TimeSpan MapAvoidance = TimeSpan.FromMinutes(45);

    /// <summary>How long a bot steps back at most.</summary>
    internal static readonly TimeSpan RetreatDuration = TimeSpan.FromSeconds(6);

    /// <summary>How long it fights again before it may step back once more, so it can't be driven around forever.</summary>
    internal static readonly TimeSpan RetreatPause = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan AttackMemory = TimeSpan.FromSeconds(3);

    private static readonly (int X, int Y)[] Directions = [(0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1)];

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private readonly Lock _lock = new();

    private readonly List<(short Map, Point Position, DateTime AtUtc)> _deaths = [];

    private readonly Dictionary<short, DateTime> _avoidedMaps = [];

    private long _retreatUntilTicks;

    /// <summary>Gets the time the bot plans with.</summary>
    public DateTime UtcNow => this._timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Gets a value indicating whether the bot steps back right now, so it doesn't attack.
    /// </summary>
    public bool IsRetreating => this.UtcNow.Ticks < Interlocked.Read(ref this._retreatUntilTicks);

    /// <summary>
    /// Remembers that a monster killed the bot.
    /// </summary>
    /// <param name="map">The number of the map.</param>
    /// <param name="position">The place.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns><c>true</c>, if the bot died here repeatedly and should avoid the place.</returns>
    public bool RegisterDeath(short map, Point position, DateTime nowUtc)
    {
        lock (this._lock)
        {
            this._deaths.RemoveAll(death => nowUtc - death.AtUtc > DeathMemory);
            this._deaths.Add((map, position, nowUtc));
            var deathsOnMap = this._deaths.Where(death => death.Map == map).ToList();
            if (deathsOnMap.Count >= DeathsUntilMapIsAvoided)
            {
                this._avoidedMaps[map] = nowUtc + MapAvoidance;
                this._deaths.RemoveAll(death => death.Map == map);
            }

            return deathsOnMap.Count(death => death.Position.EuclideanDistanceTo(position) <= PlaceRange) >= DeathsUntilPlaceIsAvoided;
        }
    }

    /// <summary>
    /// Determines whether the bot avoids a map, because monsters killed it there repeatedly.
    /// </summary>
    /// <param name="map">The number of the map.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public bool IsMapAvoided(short map, DateTime nowUtc)
    {
        lock (this._lock)
        {
            return this._avoidedMaps.Count > 0 && this._avoidedMaps.TryGetValue(map, out var until) && nowUtc < until;
        }
    }

    /// <summary>
    /// Decides if the bot steps back from the monsters around it, and where to.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="map">Its map.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns>The place to go to; <c>null</c>, if the bot stays.</returns>
    public Point? BeginRetreat(OfflinePlayer bot, GameMap map, DateTime nowUtc)
    {
        if (bot.Attributes is not { } attributes
            || nowUtc.Ticks < Interlocked.Read(ref this._retreatUntilTicks) + RetreatPause.Ticks
            || bot.GetRecentMonsterAttacker(BotTestClock.Shorten(AttackMemory, BotTestWorld.GetSpeed(bot))) is not { } attacker)
        {
            return null;
        }

        var share = attributes[Stats.CurrentHealth] / Math.Max(1f, attributes[Stats.MaximumHealth]);
        if (share >= InDanger || (share >= NearlyDead && CombatHandler.IsSafeTarget(bot, attacker.Definition)))
        {
            return null;
        }

        var monsters = map.GetAttackablesInRange(bot.Position, 2 * RetreatDistance)
            .OfType<Monster>()
            .Where(monster => monster.IsAlive && monster.SummonedBy is null)
            .Select(monster => monster.Position)
            .ToList();
        var place = FindRetreat(map, bot.Position, monsters);
        if (place is not null)
        {
            Interlocked.Exchange(ref this._retreatUntilTicks, (nowUtc + RetreatDuration).Ticks);
        }

        return place;
    }

    /// <summary>
    /// Finds the place around the bot which is the farthest away from the monsters.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="position">The place of the bot.</param>
    /// <param name="monsters">The places of the monsters.</param>
    /// <returns>The place; <c>null</c>, if every other one is nearer to a monster.</returns>
    private static Point? FindRetreat(GameMap map, Point position, List<Point> monsters)
    {
        double Safety(Point point) => monsters.Count == 0 ? 0 : monsters.Min(monster => monster.EuclideanDistanceTo(point));

        Point? best = null;
        var safety = Safety(position);
        foreach (var (x, y) in Directions)
        {
            var (targetX, targetY) = (position.X + (x * RetreatDistance), position.Y + (y * RetreatDistance));
            if (targetX is < 0 or > byte.MaxValue || targetY is < 0 or > byte.MaxValue || !map.Terrain.WalkMap[targetX, targetY])
            {
                continue;
            }

            var target = new Point((byte)targetX, (byte)targetY);
            var targetSafety = Safety(target);
            if (targetSafety > safety)
            {
                (best, safety) = (target, targetSafety);
            }
        }

        return best;
    }
}
