// <copyright file="BotTestFights.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Pathfinding;

/// <summary>
/// Lets the bots of a test run fight in pairs, every class against every other one. Several pairs fight at the same time, far
/// away from each other, on a map without monsters.
/// </summary>
/// <remarks>
/// The bots fight as they always do (see <see cref="Offline.CombatHandler"/>): with their best skill, twice a second at most. The
/// rules and the damage are those of the game between players.
/// </remarks>
internal sealed class BotTestFights
{
    /// <summary>The free ground around the middle of a fight, in each direction.</summary>
    private const int FreeGround = 5;

    /// <summary>How far the places are away from each other: nobody sees or reaches the neighbours.</summary>
    private const int PlaceDistance = 26;

    private const int StartDistance = 3;
    private const int MaximumPlaces = 10;

    private static readonly TimeSpan LookInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan WaitInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PreparePatience = TimeSpan.FromSeconds(10);

    private readonly BotTestWorld _world;
    private readonly IReadOnlyList<BotTestParticipant> _bots;
    private readonly BotTestSettings _settings;
    private readonly GameMapDefinition _map;
    private readonly IReadOnlyList<Point> _places;
    private readonly IReadOnlyList<Pair> _pairs;
    private readonly Lock _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestFights"/> class.
    /// </summary>
    /// <param name="world">The world of the run.</param>
    /// <param name="bots">The bots, all of them out of their own play.</param>
    /// <param name="settings">What the host chose.</param>
    /// <param name="ground">Where they fight.</param>
    public BotTestFights(BotTestWorld world, IReadOnlyList<BotTestParticipant> bots, BotTestSettings settings, (GameMapDefinition Map, IReadOnlyList<Point> Places) ground)
    {
        this._world = world;
        this._bots = bots;
        this._settings = settings;
        (this._map, this._places) = ground;
        var classes = bots.Select(bot => bot.ClassName).Distinct(StringComparer.Ordinal).ToList();
        this._pairs = [.. classes.SelectMany((first, index) => classes.Skip(index + 1).Select(second => new Pair(first, second)))];
    }

    /// <summary>Gets or sets when a fight ends without a winner.</summary>
    internal static TimeSpan LongestFight { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Finds the map with the most room for fights among the homes of the classes, which everybody may enter.
    /// </summary>
    /// <param name="world">The world.</param>
    /// <returns>The map and the middle of each place.</returns>
    public static (GameMapDefinition Map, IReadOnlyList<Point> Places) FindGround(BotTestWorld world)
    {
        var rules = world.FeaturePlugIns.GetPlugIn<MapRulesPlugIn>();
        var best = BotTestSettings.GetClasses(world.Configuration)
            .Select(c => c.HomeMap!)
            .Distinct()
            .Where(map => rules?.FindRule(map.Number) is not { PvpEnabled: false })
            .Select(map => (Map: map, Places: FindPlaces(new GameMapTerrain(map))))
            .MaxBy(ground => ground.Places.Count);
        return best.Places is { Count: > 0 }
            ? best
            : throw new InvalidOperationException("No home map of a class has free ground where players may fight.");
    }

    /// <summary>
    /// Gets how each pair of classes did so far.
    /// </summary>
    /// <returns>One line for each pair.</returns>
    public IReadOnlyList<BotTestFightReport> GetReport()
    {
        lock (this._sync)
        {
            return [.. this._pairs.Select(pair => new BotTestFightReport(pair.First, pair.Second, this._settings.FightsPerPair, pair.FirstWins, pair.SecondWins, pair.Undecided, pair.Time, pair.FirstDamage, pair.SecondDamage))];
        }
    }

    /// <summary>
    /// Plays all fights.
    /// </summary>
    /// <param name="cancellationToken">Ends the run.</param>
    /// <returns>The task.</returns>
    public async Task PlayAsync(CancellationToken cancellationToken)
    {
        // Every pair once, then every pair again: an early stop still says something about all of them.
        var waiting = Enumerable.Range(0, this._settings.FightsPerPair).SelectMany(_ => this._pairs).ToList();
        var places = new ConcurrentQueue<Point>(this._places);
        var running = new List<Task>();
        var busy = new ConcurrentDictionary<BotTestParticipant, bool>();
        try
        {
            while (!cancellationToken.IsCancellationRequested && (waiting.Count > 0 || running.Count > 0))
            {
                running.RemoveAll(task => task.IsCompleted);
                for (var i = 0; i < waiting.Count && !places.IsEmpty;)
                {
                    var pair = waiting[i];
                    if (this.FindFree(pair.First, busy) is not { } first || this.FindFree(pair.Second, busy) is not { } second)
                    {
                        i++;
                        continue;
                    }

                    if (!places.TryDequeue(out var place))
                    {
                        break;
                    }

                    waiting.RemoveAt(i);
                    busy[first] = busy[second] = true;
                    running.Add(FightAndLeaveAsync(pair, first, second, place));
                }

                await Task.Delay(WaitInterval, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        async Task FightAndLeaveAsync(Pair pair, BotTestParticipant first, BotTestParticipant second, Point place)
        {
            try
            {
                await this.FightAsync(pair, first, second, place, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._world.Problems.Add(true, nameof(BotTestParts.Pairs), "The test itself failed", "The test itself failed", ex);
            }
            finally
            {
                first.LastFight = second.LastFight = Stopwatch.GetTimestamp();
                places.Enqueue(place);
                busy.TryRemove(first, out _);
                busy.TryRemove(second, out _);
            }
        }
    }

    private static IReadOnlyList<Point> FindPlaces(GameMapTerrain terrain)
    {
        var result = new List<Point>();
        for (var x = FreeGround; x < 256 - FreeGround; x++)
        {
            for (var y = FreeGround; y < 256 - FreeGround && result.Count < MaximumPlaces; y++)
            {
                var place = new Point((byte)x, (byte)y);
                if (result.TrueForAll(other => Math.Max(Math.Abs(other.X - x), Math.Abs(other.Y - y)) >= PlaceDistance) && IsFreeGround(terrain, place))
                {
                    result.Add(place);
                }
            }
        }

        return result;
    }

    private static bool IsFreeGround(GameMapTerrain terrain, Point middle)
    {
        for (var x = middle.X - FreeGround; x <= middle.X + FreeGround; x++)
        {
            for (var y = middle.Y - FreeGround; y <= middle.Y + FreeGround; y++)
            {
                if (!terrain.WalkMap[x, y] || terrain.SafezoneMap[x, y])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static async ValueTask<bool> PrepareAsync(BotPlayer bot, GameMapDefinition map, Point place, CancellationToken cancellationToken)
    {
        // What it is doing at this very moment ends first.
        var end = DateTime.UtcNow + PreparePatience;
        while (bot.IsNavigating && DateTime.UtcNow < end)
        {
            await Task.Delay(LookInterval, cancellationToken).ConfigureAwait(false);
        }

        await bot.StopWalkingAsync().ConfigureAwait(false);
        await bot.WarpToAsync(new ExitGate { Map = map, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
        if (bot.CurrentMap?.Definition.Number != map.Number || bot.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return false;
        }

        await bot.RunPersistenceExclusiveAsync(bot.RefillAsync, cancellationToken).ConfigureAwait(false);
        await bot.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        bot.SetReclaimableAttributesToMaximum();
        return bot.IsAlive;
    }

    /// <summary>The bot of a class which waits the longest.</summary>
    private BotTestParticipant? FindFree(string className, ConcurrentDictionary<BotTestParticipant, bool> busy)
        => this._bots
            .Where(bot => bot.ClassName == className && !busy.ContainsKey(bot)
                && bot.Bot is { IsAlive: true, CurrentMap: not null, SelectedCharacter: not null } player
                && player.PlayerState.CurrentState == PlayerState.EnteredWorld)
            .MinBy(bot => bot.LastFight);

    private async Task FightAsync(Pair pair, BotTestParticipant firstBot, BotTestParticipant secondBot, Point middle, CancellationToken cancellationToken)
    {
        var (first, second) = (firstBot.Bot!, secondBot.Bot!);
        first.IsPaused = second.IsPaused = true;
        if (!await PrepareAsync(first, this._map, new Point((byte)(middle.X - StartDistance), middle.Y), cancellationToken).ConfigureAwait(false)
            || !await PrepareAsync(second, this._map, new Point((byte)(middle.X + StartDistance), middle.Y), cancellationToken).ConfigureAwait(false))
        {
            this._world.PartLog.Fail(BotTestParts.Pairs, first, "A bot couldn't come to its fight", $"{pair.First} - {pair.Second}");
            return;
        }

        var fight = new BotTestFight(first, second, this._settings.AllowsHealingPotions);
        first.HuntingOrigin = second.HuntingOrigin = middle;
        first.RegisterAggressor(second);
        second.RegisterAggressor(first);
        first.Fight = second.Fight = fight;
        var start = Stopwatch.GetTimestamp();
        first.IsPaused = second.IsPaused = false;
        try
        {
            while (first.IsAlive && second.IsAlive && Stopwatch.GetElapsedTime(start) < LongestFight)
            {
                await Task.Delay(LookInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            first.IsPaused = second.IsPaused = true;
            first.Fight = second.Fight = null;
        }

        this.WriteDown(pair, first, second, fight, Stopwatch.GetElapsedTime(start));
    }

    private void WriteDown(Pair pair, BotPlayer first, BotPlayer second, BotTestFight fight, TimeSpan time)
    {
        var (firstLives, secondLives) = (first.IsAlive, second.IsAlive);
        lock (this._sync)
        {
            pair.Time += time;
            pair.FirstDamage += fight.DamageOfFirst;
            pair.SecondDamage += fight.DamageOfSecond;
            if (firstLives == secondLives)
            {
                pair.Undecided++;
            }
            else if (firstLives)
            {
                pair.FirstWins++;
            }
            else
            {
                pair.SecondWins++;
            }
        }

        if (fight is { DamageOfFirst: 0, DamageOfSecond: 0 })
        {
            this._world.PartLog.Fail(BotTestParts.Pairs, first, "Two bots did no damage to each other in a whole fight", $"{pair.First} - {pair.Second}");
            return;
        }

        this._world.PartLog.Work(BotTestParts.Pairs, first.Name);
        this._world.PartLog.Work(BotTestParts.Pairs, second.Name);
    }

    private sealed class Pair(string first, string second)
    {
        public string First { get; } = first;

        public string Second { get; } = second;

        public int FirstWins { get; set; }

        public int SecondWins { get; set; }

        public int Undecided { get; set; }

        public TimeSpan Time { get; set; }

        public long FirstDamage { get; set; }

        public long SecondDamage { get; set; }
    }
}
