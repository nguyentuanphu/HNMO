// <copyright file="DoppelgangerGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>A Doppelganger event: the monsters go to the magic circle, and only a few of them may reach it.</summary>
/// <remarks>
/// Whoever has failed stays so, also after coming back. Ice walkers and larvae have the strength of the others, but don't get stronger.
/// What is in a chest depends on the rates, but not on the groups of the player, the map and the quests, and there is no money.
/// Unconfirmed: if no monster of a herd is left, the last place of the first one stays; and the interim chests lie around the killed monster.
/// </remarks>
public class DoppelgangerGame : HostedMiniGame
{
    /// <summary>How far away an opened chest can be.</summary>
    public const int ChestRange = 4;

    private const byte ChestDistance = 2;
    private const byte ContentDistance = 1;

    private static readonly TimeSpan CountdownOfIceWalkers = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OpenedChestDuration = TimeSpan.FromSeconds(2);

    private readonly DoppelgangerEventDefinition _event;
    private readonly IReadOnlyList<DoppelgangerPathArea> _areas;
    private readonly IRandomizer _random;
    private readonly DropGeneratorSource _generators;
    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _failed = [];
    private readonly Dictionary<Monster, DoppelgangerIntelligence> _walkers = [];
    private readonly HashSet<Monster> _iceWalkers = [];
    private readonly Dictionary<DoppelgangerChest, IReadOnlyList<DoppelgangerChest>> _chests = [];
    private DoppelgangerStrength _strength = new(1, 1, 1, 1);
    private bool _isStronger;
    private bool _areIceWalkersThere;
    private int _goalCount;
    private int _shownPosition;

    /// <summary>Initializes a new instance of the <see cref="DoppelgangerGame"/> class.</summary>
    /// <param name="definition">What it is.</param>
    /// <param name="gameContext">The running game.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public DoppelgangerGame(MiniGameDefinition definition, GameContext gameContext, IRandomizer? random = null)
        : base(definition, gameContext)
    {
        this._event = gameContext.FeaturePlugIns.GetPlugIn<DoppelgangerFeaturePlugIn>()?.Configuration ?? DoppelgangerDefaults.Create(gameContext.Configuration.Monsters);
        this._areas = [.. this._event.Paths.FirstOrDefault(x => x.MapNumber == this.Map.Definition.Number)?.Areas ?? []];
        this._random = random ?? Rand.GetRandomizer();
        this._generators = new(random);
    }

    /// <summary>Gets the number of monsters which have reached the magic circle.</summary>
    public int GoalCount
    {
        get
        {
            lock (this._lock)
            {
                return this._goalCount;
            }
        }
    }

    /// <inheritdoc />
    protected override TimeSpan CountdownDuration => TimeSpan.Zero;

    /// <summary>Gets the number of monsters in a herd.</summary>
    /// <param name="sizes">The settings.</param>
    /// <param name="elapsed">The time since the beginning.</param>
    /// <param name="playerCount">The number of players.</param>
    /// <returns>The number.</returns>
    public static int GetHerdSize(IEnumerable<DoppelgangerHerdSize> sizes, TimeSpan elapsed, int playerCount)
        => sizes.Where(x => x.StartsAfter <= elapsed).MaxBy(x => x.StartsAfter) is { } size ? size.BaseCount + Math.Max(0, playerCount - 1) : 0;

    /// <summary>Opens a chest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="chest">The chest.</param>
    /// <returns><c>false</c> if it's too far away, or if it or another one of its group was opened before.</returns>
    public async ValueTask<bool> TryOpenChestAsync(Player player, DoppelgangerChest chest)
    {
        if (player.CurrentMiniGame != this
            || !player.IsAlive
            || player.CurrentMap != this.Map
            || !NpcAttack.IsInRange(player.Position, chest.Position, ChestRange)
            || this.TakeChests(chest) is not { } group)
        {
            return false;
        }

        foreach (var other in group.Where(x => x != chest))
        {
            await this.RemoveAsync(other).ConfigureAwait(false);
        }

        await this.Map.NotifyAsync(chest, observer => observer.ShowAsync<IObjectGotKilledPlugIn>(x => x.ObjectGotKilledAsync(chest, player))).ConfigureAwait(false);
        if (chest.Definition.Number == this._event.InterimRewardChest?.Number && this._random.NextRandomBool(this._event.LarvaChance))
        {
            await this.SpawnLarvaeAsync(chest.Position).ConfigureAwait(false);
        }
        else
        {
            await this.DropContentAsync(player, chest).ConfigureAwait(false);
        }

        // It also goes after the end of the game.
        this.RunLater(OpenedChestDuration, () => this.RemoveAsync(chest), CancellationToken.None);
        return true;
    }

    /// <inheritdoc />
    protected override async ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        await base.OnGameStartAsync(players).ConfigureAwait(false);
        var highestLevel = players.Max(x => (int)((x.Attributes?[Stats.Level] ?? 0) + (x.Attributes?[Stats.MasterLevel] ?? 0)));
        this._strength = DoppelgangerStrength.Find(this._event.MonsterScalings, highestLevel, players.Count);
        foreach (var player in players)
        {
            this.ShowProgress(player);
        }

        this.StartTicking(this.ShowPlayInfoAsync, this._event.PlayInfoInterval, true);
    }

    /// <inheritdoc />
    protected override async ValueTask SpawnAtStartAsync()
    {
        await base.SpawnAtStartAsync().ConfigureAwait(false);
        if (this._areas.Count < 2)
        {
            throw new InvalidOperationException($"The map {this.Map.Definition.Number} has no way for the monsters of the Doppelganger event.");
        }

        this.StartTicking(this.SpawnHerdAsync, this._event.HerdInterval, true);
        foreach (var spawn in this._event.AdditionalSpawns)
        {
            this.RunLater(spawn.SpawnTime, async () =>
            {
                foreach (var monster in spawn.Monsters)
                {
                    await this.SpawnWalkerAsync(monster, true).ConfigureAwait(false);
                }
            });
        }

        if (this._event.IceWalker is { IsActive: true } iceWalker)
        {
            this.RunLater(this._event.IceWalkerSpawnTime, () => this.SpawnIceWalkersAsync(iceWalker));
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        await base.OnKilledAsync(killed, death).ConfigureAwait(false);
        if (killed is Player player)
        {
            this.Fail(player);
        }
        else if (killed is Monster monster)
        {
            bool isIceWalker;
            lock (this._lock)
            {
                this._walkers.Remove(monster);
                isIceWalker = this._iceWalkers.Remove(monster);
            }

            if (isIceWalker)
            {
                this.CheckIceWalkers();
            }

            if (this._event.InterimRewardChest is { } chest && Contains(this._event.InterimChestMonsters, monster.Definition))
            {
                await this.LeaveChestsAsync(chest, death.Position).ConfigureAwait(false);
            }
        }
        else
        {
            // Nothing else matters here.
        }
    }

    /// <inheritdoc />
    protected override void OnPlayerRemoved(Player player)
    {
        base.OnPlayerRemoved(player);
        if (this.IsEventRunning)
        {
            this.Fail(player);
        }
    }

    /// <inheritdoc />
    /// <remarks>Whoever comes back into the running game is told again how it stands.</remarks>
    protected override void OnPlayerArrived(Player player)
    {
        if (this.IsEventRunning)
        {
            this.ShowProgress(player);
        }
    }

    /// <inheritdoc />
    /// <remarks>The result comes before the end. Whoever has failed before sees neither of them.</remarks>
    protected override async ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        var isLost = this.GoalCount >= this._event.MaximumGoalCount;
        List<Player> others;
        lock (this._lock)
        {
            others = [.. finishers.Where(x => !this.HasFailed(x))];
        }

        foreach (var player in others)
        {
            ShowResult(player, isLost ? DoppelgangerResult.MonstersReachedMagicCircle : DoppelgangerResult.Success);
            player.Show<IDoppelgangerEventViewPlugIn>(x => x.ShowStateAsync(DoppelgangerState.Ended));
        }

        if (!isLost && this._event.FinalRewardChest is { } chest && others.Find(x => x.IsAlive && x.CurrentMap == this.Map) is { } first)
        {
            await this.AddChestsAsync(chest, first.Position, 1).ConfigureAwait(false);
        }
    }

    private static void ShowResult(Player player, DoppelgangerResult result) => player.Show<IDoppelgangerEventViewPlugIn>(x => x.ShowResultAsync(result));

    private static bool Contains(IEnumerable<MonsterDefinition> kinds, MonsterDefinition kind) => kinds.Any(x => x.Number == kind.Number);

    /// <summary>Gets what stays the same when a player comes back.</summary>
    private static Guid GetKey(Player player) => player.SelectedCharacter?.Id ?? default;

    /// <summary>Finds out whether a player has already failed. It's called under the lock.</summary>
    private bool HasFailed(Player player) => this._failed.Contains(GetKey(player));

    private void ShowProgress(Player player)
    {
        var count = this.GoalCount;
        player.Show<IDoppelgangerEventViewPlugIn>(x => x.ShowStateAsync(DoppelgangerState.AfterStart));
        player.Show<IDoppelgangerEventViewPlugIn>(x => x.ShowMonsterGoalAsync(count, this._event.MaximumGoalCount));
    }

    /// <summary>Tells a player once that it has failed. The others go on.</summary>
    private void Fail(Player player)
    {
        lock (this._lock)
        {
            if (!this._failed.Add(GetKey(player)))
            {
                return;
            }
        }

        ShowResult(player, DoppelgangerResult.Failed);
    }

    private ValueTask ShowPlayInfoAsync()
    {
        List<(Player, int)> players;
        int position;
        lock (this._lock)
        {
            players = [.. this.Players.Where(x => x.IsAlive && x.CurrentMap == this.Map && !this.HasFailed(x)).Select(x => (x, this.FindPlace(x)))];
            position = this._walkers.Count == 0 ? this._shownPosition : this._walkers.Values.Max(x => x.Position);
        }

        var time = this.RemainingTime;
        this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.ShowPlayInfoAsync(time, players));
        if (position != this._shownPosition)
        {
            this._shownPosition = position;
            this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.ShowMonsterPositionAsync(position));
        }

        return default;
    }

    /// <summary>Gets the first area in which a player stands; 0 outside of the way.</summary>
    private int FindPlace(Player player)
    {
        var position = player.Position;
        for (var i = 0; i < this._areas.Count; i++)
        {
            if (this._areas[i].Contains(position))
            {
                return i;
            }
        }

        return 0;
    }

    private async ValueTask SpawnHerdAsync()
    {
        var count = GetHerdSize(this._event.HerdSizes, this.ElapsedTime, this.PlayerCount);
        for (var i = 0; i < count && this.IsEventRunning && this._event.HerdMonsters.Count > 0; i++)
        {
            var kind = this._event.HerdMonsters[this._random.NextInt(0, this._event.HerdMonsters.Count)];
            await this.SpawnWalkerAsync(kind, Contains(this._event.AlwaysAttackingMonsters, kind) || this._random.NextRandomBool(this._event.AttackFirstChance)).ConfigureAwait(false);
        }
    }

    private async ValueTask SpawnWalkerAsync(MonsterDefinition kind, bool attacksFirst)
    {
        DoppelgangerStrength strength;
        lock (this._lock)
        {
            strength = this._isStronger ? this._strength.Raise(this._event.IceWalkerMissionFailedMultiplier) : this._strength;
        }

        DoppelgangerIntelligence? intelligence = null;
        await this.SpawnAsync(
            kind,
            this._areas[0].GetTiles(),
            strength,
            x => intelligence = new(x, this._areas, attacksFirst, true, () => this.ArriveAsync(x)),
            x =>
            {
                x.Stepped = intelligence!.TrackAsync;
                this._walkers[x] = intelligence;
            }).ConfigureAwait(false);
    }

    /// <summary>Lets a monster appear.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="tiles">Where it appears.</param>
    /// <param name="strength">How strong it is.</param>
    /// <param name="intelligence">Makes what decides for it.</param>
    /// <param name="register">Remembers it. It's called under the lock, before others can see it.</param>
    private ValueTask SpawnAsync(MonsterDefinition kind, TileArea tiles, DoppelgangerStrength strength, Func<Monster, INpcIntelligence> intelligence, Action<Monster>? register = null)
    {
        var area = new MonsterSpawnArea { MonsterDefinition = kind, GameMap = this.Map.Definition, X1 = tiles.X1, Y1 = tiles.Y1, X2 = tiles.X2, Y2 = tiles.Y2, Quantity = 1, SpawnTrigger = SpawnTrigger.ManuallyForEvent };
        return this.GameContext.MapInitializer.InitializeMonsterAsync(this.Map, area, this, intelligence, monster =>
        {
            monster.FirstActDelay = monster.Definition.AttackDelay;
            foreach (var (attribute, factor) in new[]
            {
                (Stats.Level, strength.Level),
                (Stats.MaximumHealth, strength.Health),
                (Stats.MinimumPhysBaseDmg, strength.Damage),
                (Stats.MaximumPhysBaseDmg, strength.Damage),
                (Stats.DefenseBase, strength.Defense),
            })
            {
                // A factor of a value which isn't there would become the value.
                if (monster.Definition.Attributes.All(x => x.AttributeDefinition != attribute))
                {
                    continue;
                }

                monster.Attributes.AddElement(new ConstantElement(factor, AggregateType.Multiplicate), attribute);
            }

            lock (this._lock)
            {
                register?.Invoke(monster);
            }
        });
    }

    /// <summary>A monster has reached the magic circle.</summary>
    private async ValueTask ArriveAsync(Monster monster)
    {
        int count;
        lock (this._lock)
        {
            if (!this.IsEventRunning || !this._walkers.Remove(monster))
            {
                return;
            }

            count = ++this._goalCount;
        }

        await this.RemoveAsync(monster).ConfigureAwait(false);
        this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.ShowMonsterGoalAsync(count, this._event.MaximumGoalCount));
        if (count >= this._event.MaximumGoalCount)
        {
            this.FinishEvent();
        }
    }

    private async ValueTask SpawnIceWalkersAsync(MonsterDefinition kind)
    {
        int? first = null;
        for (var i = this.PlayerCount; i > 0; i--)
        {
            var place = Math.Clamp(this._random.NextInt(this._event.IceWalkerMinimumPosition, this._event.IceWalkerMaximumPosition + 1), 0, this._areas.Count - 1);
            first ??= place;
            await this.SpawnAsync(kind, this._areas[place].GetTiles(), this._strength, this.StandStill, x => this._iceWalkers.Add(x)).ConfigureAwait(false);
        }

        if (first is not { } shown)
        {
            return;
        }

        lock (this._lock)
        {
            this._areIceWalkersThere = true;
        }

        this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.ShowIceWalkerAsync(shown));
        this.ShowGoldenMessage(PlayerMessage.DoppelgangerIceWalkerAppeared);
        this.RunLater(this._event.IceWalkerMissionDuration - CountdownOfIceWalkers, this.ShowCountdownAsync);
        this.RunLater(this._event.IceWalkerMissionDuration, this.EndMissionAsync);
        this.CheckIceWalkers();
    }

    /// <summary>Makes the behaviour of those who stay where they are, and attack whoever comes near.</summary>
    private DoppelgangerIntelligence StandStill(Monster monster) => new(monster, this._areas, true, false, () => default);

    private ValueTask ShowCountdownAsync()
    {
        lock (this._lock)
        {
            if (!this._areIceWalkersThere)
            {
                return default;
            }
        }

        this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.ShowIceWalkerCountdownAsync());
        return default;
    }

    /// <summary>If all ice walkers are dead, their mission is done.</summary>
    private void CheckIceWalkers()
    {
        lock (this._lock)
        {
            if (!this._areIceWalkersThere || this._iceWalkers.Count > 0)
            {
                return;
            }

            this._areIceWalkersThere = false;
        }

        this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.HideIceWalkerAsync());
        this.ShowGoldenMessage(PlayerMessage.DoppelgangerIceWalkerKilled);
    }

    /// <summary>The time for the ice walkers is over. If some are left, the monsters which come from now on are stronger.</summary>
    private async ValueTask EndMissionAsync()
    {
        List<Monster> left;
        lock (this._lock)
        {
            if (!this._areIceWalkersThere)
            {
                return;
            }

            this._areIceWalkersThere = false;
            this._isStronger = true;
            left = [.. this._iceWalkers];
            this._iceWalkers.Clear();
        }

        foreach (var monster in left)
        {
            await this.RemoveAsync(monster).ConfigureAwait(false);
        }

        this.ShowToAll<IDoppelgangerEventViewPlugIn>(x => x.HideIceWalkerAsync());
        this.ShowGoldenMessage(PlayerMessage.DoppelgangerIceWalkerEscaped);
    }

    private async ValueTask LeaveChestsAsync(MonsterDefinition kind, Point place)
    {
        var chests = await this.AddChestsAsync(kind, place, this._event.InterimChestCount).ConfigureAwait(false);
        this.RunLater(this._event.InterimChestDuration, async () =>
        {
            foreach (var chest in chests.Count > 0 ? this.TakeChests(chests[0]) ?? [] : [])
            {
                await this.RemoveAsync(chest).ConfigureAwait(false);
            }
        });
    }

    private async ValueTask<IReadOnlyList<DoppelgangerChest>> AddChestsAsync(MonsterDefinition kind, Point place, int count)
    {
        var chests = new List<DoppelgangerChest>();
        if (!kind.IsActive)
        {
            return chests;
        }

        for (var i = 0; i < count; i++)
        {
            var point = this.Map.Terrain.GetRandomCoordinate(place, ChestDistance, this._random);
            var area = new MonsterSpawnArea { MonsterDefinition = kind, GameMap = this.Map.Definition, X1 = point.X, X2 = point.X, Y1 = point.Y, Y2 = point.Y, Quantity = 1, SpawnTrigger = SpawnTrigger.ManuallyForEvent };
            chests.Add(new(area, kind, this.Map, this.GameContext.Clock));
        }

        lock (this._lock)
        {
            foreach (var chest in chests)
            {
                this._chests[chest] = chests;
            }
        }

        foreach (var chest in chests)
        {
            await chest.SpawnAsync().ConfigureAwait(false);
        }

        return chests;
    }

    /// <summary>Makes sure that nobody else opens a chest or another one of its group.</summary>
    /// <returns>The group; <c>null</c> if somebody was faster.</returns>
    private IReadOnlyList<DoppelgangerChest>? TakeChests(DoppelgangerChest chest)
    {
        lock (this._lock)
        {
            if (!this._chests.TryGetValue(chest, out var group))
            {
                return null;
            }

            foreach (var member in group)
            {
                this._chests.Remove(member);
            }

            return group;
        }
    }

    private async ValueTask SpawnLarvaeAsync(Point place)
    {
        if (this._event.Larva is not { } larva)
        {
            return;
        }

        for (var i = 0; i < this.StartPlayerCount; i++)
        {
            var point = this.Map.Terrain.GetRandomCoordinate(place, ChestDistance, this._random);
            await this.SpawnAsync(larva, new(point.X, point.Y, point.X, point.Y), this._strength, this.StandStill).ConfigureAwait(false);
        }
    }

    private async ValueTask DropContentAsync(Player player, DoppelgangerChest chest)
    {
        var catalog = this.GameContext.DropCatalog;
        var kill = new MonsterKill { Monster = catalog.GetMonster(chest.Definition), Rates = this.GameContext.DropRates.GetRates(this.Map) };
        foreach (var item in this._generators.Get(catalog).GenerateItemDrops(kill).Items)
        {
            var place = this.Map.Terrain.GetRandomCoordinate(chest.Position, ContentDistance, this._random);
            await this.Map.TryAddDropAsync(new DroppedItem(catalog.CreateItem(item), place, this.Map, this.GameContext.Configuration.ItemDropDuration, KillDrops.GetOwners(player), this.GameContext.Clock)).ConfigureAwait(false);
        }
    }

    private async ValueTask RemoveAsync(AttackableNpcBase npc)
    {
        npc.Dispose();
        await this.Map.RemoveAsync(npc).ConfigureAwait(false);
    }
}
