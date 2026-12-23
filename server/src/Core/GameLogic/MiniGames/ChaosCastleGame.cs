// <copyright file="ChaosCastleGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Pathfinding;

/// <summary>A chaos castle: everybody fights against everybody, and the floor gets smaller and smaller.</summary>
/// <param name="definition">What it is.</param>
/// <param name="gameContext">The running game.</param>
/// <param name="random">The random source; by default the static one.</param>
/// <remarks>
/// Unconfirmed: the state shows how many players and monsters are left of those at the beginning; whoever died isn't in the
/// result any more; with the same points, whoever has entered first wins.
/// </remarks>
public class ChaosCastleGame(MiniGameDefinition definition, GameContext gameContext, IRandomizer? random = null) : ScoredMiniGame(definition, gameContext), IEventDropSource
{
    /// <summary>The most players and monsters at the beginning.</summary>
    public const int MaximumObjects = 100;

    private const int PointsForMonster = 2;
    private const int PointsForPlayer = 1;
    private const int CalmPercent = 50;
    private const double BlastRadius = 3;
    private const int BlastAttempts = 5;
    private const int LongestPull = 5;
    private const byte JewelGroup = 14;
    private const short Bless = 13;
    private const short Soul = 14;

    private static readonly Point Middle = new(33, 91);

    /// <summary>How far players are pushed, by their distance to the monster.</summary>
    private static readonly (int Shortest, int Longest)[] BlastDistances = [(3, 4), (3, 4), (2, 3), (0, 1)];

    /// <summary>How many of both jewels the monsters of each level have.</summary>
    private static readonly (int Bless, int Soul)[] JewelCounts = [(0, 2), (1, 1), (1, 2), (1, 2), (2, 1), (2, 2), (2, 3)];

    private readonly IRandomizer _random = random ?? Rand.GetRandomizer();
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (int Monsters, int Players)> _killCounts = [];
    private readonly HashSet<Player> _dead = [];
    private readonly Dictionary<int, short> _jewels = [];
    private int _droppedMonsters;
    private int _stage;
    private int _startCount;
    private Player? _winner;

    /// <inheritdoc />
    public override bool AllowPlayerKilling => true;

    /// <inheritdoc />
    public override Player? Winner => Volatile.Read(ref this._winner);

    private IEnumerable<Monster> LivingMonsters => this.Map.GetObjects().OfType<Monster>().Where(x => x is { IsAlive: true, Kind: not CombatantKind.SummonedMonster });

    /// <inheritdoc />
    /// <remarks>A few monsters have a jewel. All others have nothing.</remarks>
    IEnumerable<Item> IEventDropSource.TakeDrops(AttackableNpcBase monster)
    {
        short number;
        lock (this._lock)
        {
            if (!this._jewels.Remove(++this._droppedMonsters, out number))
            {
                return [];
            }
        }

        var jewel = this.GameContext.Configuration.Items.FirstOrDefault(x => x.Group == JewelGroup && x.Number == number)
            ?? throw new InvalidOperationException($"The jewel {number} isn't configured.");
        return [new TemporaryItem { Definition = jewel, Durability = 1 }];
    }

    /// <inheritdoc />
    /// <remarks>Whoever leaves for good counts like a killed one, but nobody counts twice.</remarks>
    internal override async ValueTask OnLeftAsync(Player player, Point position)
    {
        await base.OnLeftAsync(player, position).ConfigureAwait(false);
        lock (this._lock)
        {
            if (!this.IsEventRunning || this._dead.Contains(player) || this.CanComeBack(player))
            {
                return;
            }
        }

        await this.CountAsync(player).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        await base.OnGameStartAsync(players).ConfigureAwait(false);
        this.ShowState(ChaosCastleStatus.Started);
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: if there are too many places, the first ones in their stored order get a monster.</remarks>
    protected override async ValueTask SpawnAtStartAsync()
    {
        var areas = this.Map.Definition.MonsterSpawns
            .Where(x => x.SpawnTrigger is SpawnTrigger.OnceAtEventStart or SpawnTrigger.AutomaticDuringEvent && x.MonsterDefinition is { IsActive: true })
            .Take(Math.Max(0, MaximumObjects - this.StartPlayerCount));
        foreach (var area in areas)
        {
            await this.GameContext.MapInitializer.InitializeSpawnAsync(this.Map, area, this).ConfigureAwait(false);
        }

        var count = this.LivingMonsters.Count();
        this._startCount = count + this.StartPlayerCount;
        this.HideJewels(count);
        this.StartTicking(this.TickAsync);
    }

    /// <inheritdoc />
    protected override async ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        await base.OnKilledAsync(killed, death).ConfigureAwait(false);
        if (killed is Player player)
        {
            lock (this._lock)
            {
                this._dead.Add(player);
            }

            if ((death.Killer as Player ?? death.Killer.Owner as Player) is { } killer && killer != player && killer.CurrentMiniGame == this)
            {
                this.CountKill(killer, 0, 1);
                this.AddPoints(killer, PointsForPlayer);
            }
        }
        else if (killed is Monster { Kind: not CombatantKind.SummonedMonster } monster && !this._random.NextRandomBool(CalmPercent))
        {
            await this.ExplodeAsync(monster.Position).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override void OnMonsterKilled(Player player, AttackableNpcBase monster)
    {
        this.CountKill(player, 1, 0);
        this.AddPoints(player, PointsForMonster);
    }

    /// <inheritdoc />
    protected override async ValueTask OnChangedAsync(MiniGameChangeEvent change)
    {
        await base.OnChangedAsync(change).ConfigureAwait(false);
        if (change.NumberOfKills <= 0)
        {
            // It only opens the floor for the fight.
            return;
        }

        Interlocked.Increment(ref this._stage);
        foreach (var player in this.Players.Where(x => x.CurrentMap == this.Map && !this.IsWalkable(x.Position)))
        {
            await player.KillInstantlyAsync().ConfigureAwait(false);
        }

        foreach (var monster in this.LivingMonsters.Where(x => !this.IsWalkable(x.Position)).ToList())
        {
            if (this.FindGround(monster.Position) is { } ground)
            {
                await monster.MoveAsync(ground).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    protected override void OnPlayerRemoved(Player player)
    {
        base.OnPlayerRemoved(player);
        this.ShowState(player, ChaosCastleStatus.Ended);
    }

    /// <inheritdoc />
    protected override ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        this.ShowState(ChaosCastleStatus.Ended);
        var survivors = finishers.Where(x => x.IsAlive && x.CurrentMap == this.Map).ToList();
        Volatile.Write(ref this._winner, survivors.MaxBy(this.GetPoints));
        return base.GameEndedAsync(survivors);
    }

    /// <inheritdoc />
    protected override void ShowScores(IReadOnlyList<MiniGameScore> scores)
    {
        foreach (var score in scores)
        {
            (int Monsters, int Players) kills;
            lock (this._lock)
            {
                kills = this._killCounts.GetValueOrDefault(score.Player.Name);
            }

            score.Player.Show<IChaosCastleScoreTableViewPlugin>(x => x.ShowScoreTableAsync(score.Player == this.Winner, score.Player.Name, kills.Monsters, kills.Players, score.ShownExperience));
        }
    }

    private ValueTask TickAsync()
    {
        this.ShowState(Volatile.Read(ref this._stage) switch
        {
            0 => ChaosCastleStatus.Running,
            1 => ChaosCastleStatus.RunningShrinkingStageOne,
            2 => ChaosCastleStatus.RunningShrinkingStageTwo,
            _ => ChaosCastleStatus.RunningShrinkingStageThree,
        });
        if (this.PlayerCount == 0 || (this.PlayerCount == 1 && !this.LivingMonsters.Any()))
        {
            this.FinishEvent();
        }

        return default;
    }

    private void ShowState(ChaosCastleStatus status)
    {
        foreach (var player in this.Players)
        {
            this.ShowState(player, status);
        }
    }

    private void ShowState(Player player, ChaosCastleStatus status)
    {
        var time = this.RemainingTime;
        var left = this.LivingMonsters.Count() + this.PlayerCount;
        player.Show<IChaosCastleStateViewPlugin>(x => x.UpdateStateAsync(status, time, Math.Max(left, this._startCount), left));
    }

    private void CountKill(Player player, int monsters, int players)
    {
        lock (this._lock)
        {
            var old = this._killCounts.GetValueOrDefault(player.Name);
            this._killCounts[player.Name] = (old.Monsters + monsters, old.Players + players);
        }
    }

    /// <summary>Decides beforehand which of the killed monsters have a jewel.</summary>
    private void HideJewels(int monsterCount)
    {
        var (bless, soul) = JewelCounts[Math.Clamp(this.Definition.GameLevel, 1, JewelCounts.Length) - 1];
        lock (this._lock)
        {
            foreach (var number in Enumerable.Repeat(Bless, bless).Concat(Enumerable.Repeat(Soul, soul)).Take(monsterCount))
            {
                int index;
                do
                {
                    index = this._random.NextInt(1, monsterCount + 1);
                }
                while (!this._jewels.TryAdd(index, number));
            }
        }
    }

    /// <summary>Pushes the players around a killed monster away. Whoever lands where the floor is missing dies.</summary>
    /// <remarks>
    /// Unconfirmed: in both directions away from the monster, or to a random side if the player stands on the same line; the longest
    /// distance is possible, too; a place behind a wall is drawn again, up to five times, and then nothing happens.
    /// </remarks>
    private async ValueTask ExplodeAsync(Point center)
    {
        foreach (var player in this.Players.Where(x => x.IsAlive && x.CurrentMap == this.Map))
        {
            var distance = center.EuclideanDistanceTo(player.Position);
            if (distance > BlastRadius || this.FindBlastTarget(center, player.Position, BlastDistances[(int)distance]) is not { } target)
            {
                continue;
            }

            if (target != player.Position)
            {
                await player.MoveAsync(target).ConfigureAwait(false);
            }

            if (!this.IsWalkable(target))
            {
                await player.KillInstantlyAsync().ConfigureAwait(false);
            }
        }
    }

    private Point? FindBlastTarget(Point center, Point start, (int Shortest, int Longest) distances)
    {
        for (var i = 0; i < BlastAttempts; i++)
        {
            var x = start.X + (this.GetSide(start.X - center.X) * this._random.NextInt(distances.Shortest, distances.Longest + 1));
            var y = start.Y + (this.GetSide(start.Y - center.Y) * this._random.NextInt(distances.Shortest, distances.Longest + 1));
            if (x is >= 0 and <= byte.MaxValue && y is >= 0 and <= byte.MaxValue && (this.Map.Terrain.AttributeMap[x, y] & (byte)TerrainAttributeType.Blocked) == 0)
            {
                return new((byte)x, (byte)y);
            }
        }

        return null;
    }

    private int GetSide(int difference) => difference != 0 ? Math.Sign(difference) : this._random.NextRandomBool() ? 1 : -1;

    /// <summary>Finds the next place with ground on the way to the middle: along Y, along X, or both, up to five tiles away.</summary>
    /// <remarks>Unconfirmed: a shorter way in any direction comes before a longer one; without a place the monster stays.</remarks>
    private Point? FindGround(Point start)
    {
        var (x, y) = (Math.Sign(Middle.X - start.X), Math.Sign(Middle.Y - start.Y));
        for (var distance = 1; distance <= LongestPull; distance++)
        {
            foreach (var (stepX, stepY) in new[] { (0, y), (x, 0), (x, y) })
            {
                var target = new Point((byte)(start.X + (stepX * distance)), (byte)(start.Y + (stepY * distance)));
                if (this.IsWalkable(target))
                {
                    return target;
                }
            }
        }

        return null;
    }

    private bool IsWalkable(Point point) => this.Map.Terrain.WalkMap[point.X, point.Y];
}
