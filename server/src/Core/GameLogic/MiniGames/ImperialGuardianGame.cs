// <copyright file="ImperialGuardianGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>A game in the fortress of the Imperial Guardian: a few zones, one after the other, whose monsters have to be defeated in time.</summary>
/// <remarks>
/// Its level is the day, from 1 for Monday to 7 for Sunday. Nobody checks where the players are; only the deaths of the monsters count.
/// If the next zone waits for the end of the time, the players are only told then that they have won the last one; a game whose
/// whole time is over is lost; whoever is dead at the end of the game still leaves its drops; and whoever destroys a gate or a statue gets
/// the same as for everything else which can be destroyed.
/// </remarks>
public class ImperialGuardianGame : HostedMiniGame
{
    /// <summary>The day on which there are more zones and more experience, but no fragments.</summary>
    public const int Sunday = 7;

    private const byte FragmentGroup = 14;
    private const byte FragmentDistance = 1;
    private const int WavesPerDay = 10;
    private static readonly TimeSpan FirstStandbyDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ShortestExit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FragmentOwnerTime = TimeSpan.FromSeconds(10);

    private readonly ImperialGuardianEventDefinition _event;
    private readonly IRandomizer _random;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _lootEnd = new();
    private readonly List<ImperialGuardianGate> _gates = [];
    private readonly List<AttackableNpcBase> _monsters = [];
    private readonly ImperialGuardianWeather _weather;
    private Phase _phase;
    private DoppelgangerStrength _strength = new(1, 1, 1, 1);
    private bool _isCleared;
    private bool _isWon;

    /// <summary>Initializes a new instance of the <see cref="ImperialGuardianGame"/> class.</summary>
    /// <param name="definition">What it is.</param>
    /// <param name="gameContext">The running game.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public ImperialGuardianGame(MiniGameDefinition definition, GameContext gameContext, IRandomizer? random = null)
        : base(definition, gameContext)
    {
        this._event = gameContext.FeaturePlugIns.GetPlugIn<ImperialGuardianFeaturePlugIn>()?.Configuration ?? new();
        this._random = random ?? Rand.GetRandomizer();
        this._logger = gameContext.LoggerFactory.CreateLogger<ImperialGuardianGame>();
        this._weather = (ImperialGuardianWeather)this._random.NextInt(0, Enum.GetValues<ImperialGuardianWeather>().Length);
        this._phase = new(0, ImperialGuardianTimerType.Standby, this.EnterEndsAtUtc + FirstStandbyDuration);
        this.ZoneCount = GetZoneCount(this.Map.Definition.MonsterSpawns, this.Day);
    }

    /// <summary>Gets the number of zones.</summary>
    public int ZoneCount { get; }

    /// <summary>Gets the zone which is played, beginning with 0.</summary>
    public int Zone => this.CurrentPhase.Zone;

    /// <inheritdoc />
    protected override TimeSpan MinimumEnterDuration => TimeSpan.Zero;

    /// <inheritdoc />
    /// <remarks>The game has its own standby.</remarks>
    protected override TimeSpan CountdownDuration => TimeSpan.Zero;

    private byte Day => (byte)this.Definition.GameLevel;

    private Phase CurrentPhase
    {
        get => Volatile.Read(ref this._phase);
        set => Volatile.Write(ref this._phase, value);
    }

    /// <summary>Gets the number of the wave with which everything of a zone comes.</summary>
    /// <param name="day">The day.</param>
    /// <param name="zone">The zone, beginning with 0.</param>
    /// <returns>The number.</returns>
    public static byte GetWave(int day, int zone) => (byte)((day * WavesPerDay) + zone);

    /// <summary>Gets the number of the zones of a day.</summary>
    /// <param name="spawns">Everybody who comes to the map.</param>
    /// <param name="day">The day.</param>
    /// <returns>The number, which is at least 1.</returns>
    public static int GetZoneCount(IEnumerable<MonsterSpawnArea> spawns, int day)
        => spawns.Where(x => x.SpawnTrigger == SpawnTrigger.OnceAtWaveStart && x.WaveNumber / WavesPerDay == day).Select(x => x.WaveNumber % WavesPerDay).DefaultIfEmpty().Max() + 1;

    /// <summary>Gets the experience for the last zone, without the rate of the server.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="level">The level of the player, together with its master level.</param>
    /// <param name="day">The day.</param>
    /// <returns>The experience; 0 if there is none for the level.</returns>
    public static int GetExperience(ImperialGuardianEventDefinition settings, int level, int day)
    {
        var amount = (long)(settings.ExperienceRewards.Where(x => x.MaximumPlayerLevel >= level).MinBy(x => x.MaximumPlayerLevel)?.Experience ?? 0);
        return (int)Math.Clamp(day == Sunday ? amount * settings.SundayExperienceMultiplier : amount, 0, int.MaxValue);
    }

    /// <summary>Gets the number of fragments which a boss drops.</summary>
    /// <param name="chances">The chances in percent for one, for two, and so on.</param>
    /// <param name="roll">A random number from 0 to 99.</param>
    /// <returns>The number; 0 if the chances don't reach the random number.</returns>
    public static int GetFragmentCount(IEnumerable<int> chances, int roll)
    {
        var (count, limit) = (0, 0);
        foreach (var chance in chances)
        {
            count++;
            limit += chance;
            if (roll < limit)
            {
                return count;
            }
        }

        return 0;
    }

    /// <summary>Finds out how strong monsters, gates and statues are.</summary>
    /// <param name="scalings">The settings.</param>
    /// <param name="highestLevel">The highest level of a player, together with its master level.</param>
    /// <returns>The strength. Above the highest stored level the settings of that one count.</returns>
    public static DoppelgangerStrength FindStrength(IEnumerable<ImperialGuardianMonsterScaling> scalings, int highestLevel)
    {
        var sorted = scalings.OrderBy(x => x.MaximumPlayerLevel).ToList();
        return (sorted.Find(x => x.MaximumPlayerLevel >= highestLevel) ?? sorted.LastOrDefault()) is { } scaling
            ? new(scaling.LevelMultiplier, scaling.HealthMultiplier, scaling.DamageMultiplier, scaling.DefenseMultiplier)
            : new(1, 1, 1, 1);
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await this._lootEnd.CancelAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async ValueTask OnOpenedAsync()
    {
        await base.OnOpenedAsync().ConfigureAwait(false);
        await this.SpawnAsync(this.IsGate).ConfigureAwait(false);
        this.StartTicking(this.TickAsync, isFirstAtOnce: true);
    }

    /// <inheritdoc />
    /// <remarks>The gates of the first zone are already there, and nobody could hurt them until now.</remarks>
    protected override async ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        await base.OnGameStartAsync(players).ConfigureAwait(false);
        this._strength = FindStrength(this._event.MonsterScalings, players.Select(GetLevel).DefaultIfEmpty().Max());
        foreach (var gate in this.GetGates())
        {
            this._strength.ApplyTo(gate.Npc);
            gate.Npc.RestoreHealth();
        }

        this.CurrentPhase = new(0, ImperialGuardianTimerType.Standby, this.GameContext.Clock.UtcNow + FirstStandbyDuration) { HasGameBegun = true };
    }

    /// <inheritdoc />
    protected override async ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        await base.OnKilledAsync(killed, death).ConfigureAwait(false);
        if (killed is not AttackableNpcBase npc)
        {
            return;
        }

        if (this.GetGates().Find(x => x.Npc == npc) is { } gate)
        {
            this.Open(gate);
        }
        else if (this.Day != Sunday && this._event.FragmentDrops.FirstOrDefault(x => x.MonsterNumber == npc.Definition.Number) is { } drop)
        {
            await this.DropFragmentsAsync(drop.ItemNumber, death).ConfigureAwait(false);
        }
        else
        {
            // Every tick counts the monsters which are left.
        }
    }

    /// <inheritdoc />
    /// <remarks>Whoever comes back after a lost connection may still have the areas of gates as blocked which are destroyed since then.</remarks>
    protected override void OnPlayerArrived(Player player)
    {
        var areas = this.GetGates().Where(x => x.Area is not null).ToLookup(x => !x.IsDestroyed, x => x.Area!.Value);
        foreach (var isBlocked in new[] { false, true })
        {
            if (areas[isBlocked].ToList() is { Count: > 0 } changed)
            {
                player.Show<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(TerrainAttributeType.Water, isBlocked, changed));
            }
        }

        this.ShowEntry(player);
    }

    /// <inheritdoc />
    /// <remarks>Those who are just dying leave the map by themselves, after their drops.</remarks>
    protected override bool IsRemovedAtEnd(NonPlayerCharacter npc) => base.IsRemovedAtEnd(npc) && npc is not AttackableNpcBase { IsAlive: false };

    /// <inheritdoc />
    protected override async ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        await base.GameEndedAsync(finishers).ConfigureAwait(false);
        foreach (var player in finishers)
        {
            var experience = this._isWon ? GetExperience(this._event, GetLevel(player), this.Day) : 0;
            await this.RunLoggedAsync(() => MiniGameRewards.GiveExperienceAsync(this.GameContext, player, experience)).ConfigureAwait(false);
            ShowResult(player, this._isWon ? ImperialGuardianResult.Success : ImperialGuardianResult.Failed, experience);
            if (this._isWon && player.SelectedCharacter is { } character)
            {
                await ExtraEventPrizesPlugIn.TryAwardAsync(
                    player,
                    ExtraEventPrizeKind.ImperialGuardian,
                    $"extraprize:ImperialGuardian:{this.RefundInstanceId:N}:{character.Id:N}").ConfigureAwait(false);
            }
        }

        if (this._isWon)
        {
            var exit = this.Definition.ExitDuration > ShortestExit ? this.Definition.ExitDuration : ShortestExit;
            this.CurrentPhase = new(this.Zone, ImperialGuardianTimerType.LootTime, this.GameContext.Clock.UtcNow + exit);
            this.StartTicking(this.ShowTimerAsync, null, true, this._lootEnd.Token);
        }
    }

    private static int GetLevel(Player player) => (int)((player.Attributes?[Stats.Level] ?? 0) + (player.Attributes?[Stats.MasterLevel] ?? 0));

    private static void ShowResult(Player player, ImperialGuardianResult result, int experience) => player.Show<IImperialGuardianViewPlugIn>(x => x.ShowResultAsync(result, experience));

    private List<ImperialGuardianGate> GetGates()
    {
        lock (this._lock)
        {
            return [.. this._gates];
        }
    }

    private bool IsGate(MonsterDefinition kind)
        => this._event.BlockingGateNumbers.Contains(kind.Number) || this._event.EarlyAttackableGateNumbers.Contains(kind.Number) || this._event.LateAttackableGateNumbers.Contains(kind.Number);

    private TimeSpan GetTimeLeft(Phase phase)
    {
        var left = phase.EndsAt - this.GameContext.Clock.UtcNow;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private void ShowEntry(Player player)
    {
        var phase = this.CurrentPhase;
        var time = this.GetTimeLeft(phase);
        player.Show<IImperialGuardianViewPlugIn>(x => x.ShowEnterResultAsync(ImperialGuardianEnterResult.Success, this.Day, phase.Zone, this._weather, time));
    }

    private ValueTask ShowTimerAsync()
    {
        var phase = this.CurrentPhase;
        var time = this.GetTimeLeft(phase);
        var count = phase.Type == ImperialGuardianTimerType.TimeAttack ? this._monsters.Count(x => x.IsAlive) : 0;
        this.ShowToAll<IImperialGuardianViewPlugIn>(x => x.ShowTimerAsync(phase.Type, time, count));
        return default;
    }

    /// <summary>Looks each second how the game goes on. Only this changes the zones, so nothing happens twice.</summary>
    /// <remarks>Whatever changes a zone is only noticed by the next look, up to a second later.</remarks>
    private async ValueTask TickAsync()
    {
        var phase = this.CurrentPhase;
        var isTimeOver = this.GetTimeLeft(phase) == TimeSpan.Zero;
        if (phase.Type == ImperialGuardianTimerType.TimeAttack)
        {
            if (!await this.PlayZoneAsync(isTimeOver).ConfigureAwait(false))
            {
                return;
            }
        }
        else if (phase.HasGameBegun && isTimeOver && this.IsEventRunning)
        {
            await this.BeginZoneAsync(phase.Zone).ConfigureAwait(false);
        }
        else
        {
            // It's still standby.
        }

        await this.ShowTimerAsync().ConfigureAwait(false);
    }

    private async ValueTask BeginZoneAsync(int zone)
    {
        this._isCleared = false;
        this._monsters.Clear();
        this.LetAttack(this._event.EarlyAttackableGateNumbers);
        await this.SpawnAsync(x => !this.IsGate(x)).ConfigureAwait(false);
        this.CurrentPhase = new(zone, ImperialGuardianTimerType.TimeAttack, this.GameContext.Clock.UtcNow + this._event.ZoneDuration) { HasGameBegun = true };
    }

    /// <summary>Looks whether the zone is won or lost.</summary>
    /// <returns><c>false</c> if the game is over.</returns>
    private async ValueTask<bool> PlayZoneAsync(bool isTimeOver)
    {
        if (!this.Players.Any(x => x.IsAlive))
        {
            this.FinishEvent();
            return false;
        }

        if (!this._isCleared && !this._monsters.Exists(x => x.IsAlive))
        {
            this._isCleared = true;
            this.LetAttack(this._event.LateAttackableGateNumbers);
        }

        if (!this._isCleared)
        {
            if (isTimeOver)
            {
                this.FinishEvent();
            }

            return !isTimeOver;
        }

        if (this.Zone + 1 >= this.ZoneCount)
        {
            this._isWon = true;
            this.FinishEvent();
            return false;
        }

        if (this._event.StartNextZoneWhenCleared || isTimeOver)
        {
            await this.PrepareNextZoneAsync().ConfigureAwait(false);
        }

        return true;
    }

    private async ValueTask PrepareNextZoneAsync()
    {
        this.ShowToAll<IImperialGuardianViewPlugIn>(x => x.ShowResultAsync(ImperialGuardianResult.ZoneCleared, 0));
        this.CurrentPhase = new(this.Zone + 1, ImperialGuardianTimerType.Standby, this.GameContext.Clock.UtcNow + this._event.StandbyDuration) { HasGameBegun = true };
        await this.SpawnAsync(this.IsGate).ConfigureAwait(false);
        foreach (var player in this.Players)
        {
            this.ShowEntry(player);
        }
    }

    /// <summary>Lets gates be attacked from now on.</summary>
    private void LetAttack(ICollection<short> numbers)
    {
        foreach (var gate in this.GetGates().Where(x => numbers.Contains(x.Npc.Definition.Number)))
        {
            gate.Npc.IsUntouchable = false;
        }
    }

    /// <summary>Lets a part of the present zone appear.</summary>
    private async ValueTask SpawnAsync(Func<MonsterDefinition, bool> isWanted)
    {
        var wave = GetWave(this.Day, this.Zone);
        foreach (var area in this.Map.Definition.MonsterSpawns
            .Where(x => x.SpawnTrigger == SpawnTrigger.OnceAtWaveStart && x.WaveNumber == wave && x.MonsterDefinition is { } kind && isWanted(kind))
            .ToList())
        {
            await this.GameContext.MapInitializer.InitializeSpawnAsync(this.Map, area, this, this.Prepare, x => new ImperialGuardianIntelligence(x, this._event)).ConfigureAwait(false);
        }

        foreach (var gate in this.GetGates().Where(x => x.Npc.SpawnArea.WaveNumber == wave && isWanted(x.Npc.Definition)))
        {
            this.ChangeArea(gate, true);
        }
    }

    private void Prepare(NonPlayerCharacter npc)
    {
        if (npc is Trap || this._event.TrapNumbers.Contains(npc.Definition.Number))
        {
            npc.IsHidden = true;
            return;
        }

        if (npc is not AttackableNpcBase target)
        {
            return;
        }

        this._strength.ApplyTo(target);
        if (!this.IsGate(npc.Definition))
        {
            this._monsters.Add(target);
            return;
        }

        // Statues can neither be poisoned nor bleed, just like gates.
        (target.IsUntouchable, target.IsLifeless) = (true, true);
        var area = npc.SpawnArea;
        lock (this._lock)
        {
            this._gates.Add(new(target, this._event.BlockingGateNumbers.Contains(npc.Definition.Number) ? ImperialGuardianGate.GetArea(area.X1, area.Y1, area.Direction) : null));
        }
    }

    private void Open(ImperialGuardianGate gate)
    {
        lock (this._lock)
        {
            gate.IsDestroyed = true;
        }

        this.ChangeArea(gate, false);
    }

    /// <summary>Blocks the area of a gate, or opens it, and shows that to everybody on the map. The others are told on their arrival.</summary>
    private void ChangeArea(ImperialGuardianGate gate, bool isBlocked)
    {
        if (gate.Area is not { } area)
        {
            return;
        }

        for (int x = area.StartX; x <= area.EndX; x++)
        {
            for (int y = area.StartY; y <= area.EndY; y++)
            {
                this.Map.Terrain.ApplyTerrainAttribute((byte)x, (byte)y, (byte)TerrainAttributeType.Water, isBlocked);
            }
        }

        foreach (var player in this.Players.Where(x => x.CurrentMap == this.Map))
        {
            player.Show<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(TerrainAttributeType.Water, isBlocked, [area]));
        }
    }

    /// <summary>Lets the fragments fall. At first only the killer may take them, but not its party.</summary>
    /// <remarks>A fragment which isn't in the data is left out, and that is only logged.</remarks>
    private async ValueTask DropFragmentsAsync(short number, DeathInformation death)
    {
        var count = GetFragmentCount(this._event.FragmentCountChances, this._random.NextInt(0, 100));
        var clock = this.GameContext.Clock;
        if (this.GameContext.Configuration.Items.FirstOrDefault(x => x.Group == FragmentGroup && x.Number == number) is not { } kind)
        {
            this._logger.LogWarning("The fragment {Group}/{Number} of the Imperial Guardian doesn't exist.", FragmentGroup, number);
            return;
        }

        IReadOnlyCollection<Player> owners = death.Killer is Player killer ? [killer] : [];
        for (var i = 0; i < count; i++)
        {
            var place = i == 0 ? death.Position : this.Map.Terrain.GetRandomCoordinate(death.Position, FragmentDistance, this._random);
            var item = new TemporaryItem { Definition = kind, Durability = 1 };
            await this.Map.TryAddDropAsync(new DroppedItem(item, place, this.Map, this.GameContext.Configuration.ItemDropDuration, owners, clock) { OwnedUntil = clock.UtcNow + FragmentOwnerTime }).ConfigureAwait(false);
        }
    }

    /// <summary>What the game waits for.</summary>
    /// <param name="Zone">The zone.</param>
    /// <param name="Type">What the time stands for.</param>
    /// <param name="EndsAt">The end of the time.</param>
    private sealed record Phase(int Zone, ImperialGuardianTimerType Type, DateTime EndsAt)
    {
        /// <summary>Gets a value indicating whether nobody can enter any more.</summary>
        public bool HasGameBegun { get; init; }
    }
}
