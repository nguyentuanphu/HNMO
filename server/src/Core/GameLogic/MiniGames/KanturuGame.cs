// <copyright file="KanturuGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>
/// The Kanturu event: the players fight against Maya and the Nightmare. Afterwards the tower behind the barrier is open for a day.
/// If the game with the victory is gone, another one with only the open tower takes its place.
/// </summary>
/// <param name="definition">What it is.</param>
/// <param name="gameContext">The running game.</param>
/// <param name="start">What starts it and knows how long the tower is open; <c>null</c> without it.</param>
/// <param name="towerEnd">The end of the time of the tower, if there is only the tower.</param>
public class KanturuGame(MiniGameDefinition definition, GameContext gameContext, KanturuStartPlugIn? start, DateTime? towerEnd) : HostedMiniGame(definition, gameContext)
{
    private const short MayaLeftHand = 362;
    private const short MayaRightHand = 363;
    private const uint DeadlyDamage = int.MaxValue;
    private const int Running = 0;
    private const int Won = 1;
    private const int Lost = 2;

    private static readonly TimeSpan TowerWaitTime = TimeSpan.FromMinutes(5);

    private readonly KanturuEventDefinition _settings = start?.EventDefinition ?? KanturuEventDefinition.CreateDefault();
    private readonly Dictionary<KanturuWaveGroup, DateTime> _groupEnds = [];
    private readonly bool _isOnlyTower = towerEnd is not null;
    private DateTime _towerEnd = towerEnd ?? default;
    private int _outcome = towerEnd is null ? Running : Won;
    private volatile Stage _stage = towerEnd is null ? new(KanturuState.MayaBattle, 1) : new(KanturuState.Tower, 1);
    private volatile bool _isTowerOpen = towerEnd is not null;
    private volatile bool _isStandby;
    private volatile bool _isMayaAwake;
    private volatile bool _isStoneRainNext;
    private volatile bool _isNightmareThere;
    private volatile bool _isNightmareFleeing;
    private volatile bool _hasVisitor;
    private volatile KillCount? _kills;
    private volatile int _monsterCount;
    private float _lowestLimit = float.MaxValue;

    /// <inheritdoc />
    /// <remarks>Players can enter in the pauses of the fight, and later the open tower.</remarks>
    public override bool AllowEnterWhilePlaying => this._isStandby || this._isTowerOpen;

    /// <inheritdoc />
    public override bool SkipMapEntryRequirements => this._isTowerOpen;

    /// <summary>Gets a value indicating whether the fight is won. Then it doesn't stand in the way of the next event.</summary>
    internal bool IsWon => Volatile.Read(ref this._outcome) == Won;

    /// <summary>Gets a value indicating whether this instance only keeps an already-conquered tower open.</summary>
    internal bool IsOnlyTower => this._isOnlyTower;

    /// <inheritdoc />
    protected override TimeSpan MinimumEnterDuration => TimeSpan.Zero;

    /// <inheritdoc />
    protected override TimeSpan EnterTime => towerEnd is null ? base.EnterTime : TimeSpan.Zero;

    /// <inheritdoc />
    protected override TimeSpan CountdownDuration => this._isOnlyTower ? TimeSpan.Zero : TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    protected override int MinimumPlayerCount => this._isOnlyTower ? 0 : base.MinimumPlayerCount;

    /// <inheritdoc />
    protected override bool NeedsPlayersAtStart => !this._isOnlyTower;

    private DateTime Now => this.GameContext.Clock.UtcNow;

    private int LivingPlayers => this.Players.Count(x => x.IsAlive);

    /// <inheritdoc />
    /// <remarks>No wave counts as active, so that nothing comes again and changes the numbers.</remarks>
    public override bool IsSpawnWaveActive(byte waveNumber) => false;

    /// <summary>Makes the game which is necessary now.</summary>
    /// <param name="definition">What it is.</param>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The game: only the tower, if it's still open, or else the whole event.</returns>
    internal static KanturuGame Create(MiniGameDefinition definition, GameContext gameContext)
    {
        var start = KanturuStartPlugIn.Find(gameContext);
        return new(definition, gameContext, start, start?.GetTowerEnd(gameContext.Clock.UtcNow));
    }

    /// <summary>Gets what the gateway says about this game.</summary>
    /// <returns>The state; <c>null</c> if the game is over.</returns>
    internal KanturuInfo? GetInfo()
    {
        var stage = this._stage;
        return this.State switch
        {
            MiniGameState.Open or MiniGameState.Closed or MiniGameState.Playing when stage.State == KanturuState.Tower
                => new(stage.State, stage.Detail, this.IsJoinable, this.LivingPlayers, this.GetTimeUntil(this._towerEnd)),
            MiniGameState.Open => new(KanturuState.MayaBattle, 1, true, this.LivingPlayers, TimeSpan.Zero),
            MiniGameState.Closed => new(KanturuState.MayaBattle, 0, false, this.LivingPlayers, TimeSpan.Zero),
            MiniGameState.Playing when this._isStandby => new(KanturuState.MayaBattle, 1, true, this.LivingPlayers, TimeSpan.Zero),
            MiniGameState.Playing => new(stage.State, stage.Detail, false, this.LivingPlayers, TimeSpan.Zero),
            _ => null,
        };
    }

    /// <inheritdoc />
    /// <remarks>Whoever comes to the open tower arrives behind the battlefield of Maya.</remarks>
    internal override ExitGate? GetEntrance()
        => this._isTowerOpen && this._settings.Phases.FirstOrDefault(x => x.Transition is not null)?.Transition is { } way
            ? new() { Map = this.Map.Definition, X1 = way.EntryPointX, X2 = way.EntryPointX, Y1 = way.EntryPointY, Y2 = way.EntryPointY }
            : base.GetEntrance();

    /// <inheritdoc />
    protected override ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        _ = BackgroundWork.StartAsync(async () =>
        {
            await this.RunLoggedAsync(this.RunCourseAsync).ConfigureAwait(false);
            this.FinishEvent();
        });
        return default;
    }

    /// <inheritdoc />
    protected override ValueTask SpawnAtStartAsync() => this._isOnlyTower ? default : base.SpawnAtStartAsync();

    /// <inheritdoc />
    /// <remarks>After a victory the time of the tower counts, and not the time of the game.</remarks>
    protected override async Task WaitForEndAsync()
    {
        if (!this._isOnlyTower)
        {
            await base.WaitForEndAsync().ConfigureAwait(false);
        }

        if (!this.TryDecide(Lost))
        {
            await this.WaitUntilFinishedAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        if (!this.IsWon)
        {
            this.ShowText(this._settings.DefeatMessageKey);
            this.ShowToAll<IKanturuEventViewPlugIn>(x => x.ShowBattleResultAsync(false));
        }

        return default;
    }

    /// <inheritdoc />
    /// <remarks>Whoever comes back after a lost connection doesn't have to wait for the next change either.</remarks>
    protected override void OnPlayerArrived(Player player)
    {
        this._hasVisitor = true;
        if (!this.IsEventRunning && !this._isTowerOpen)
        {
            return;
        }

        var stage = this._stage;
        player.Show<IKanturuEventViewPlugIn>(x => x.ShowStateChangeAsync(stage.State, stage.Detail));
        if (stage.End is { } end && this.GetTimeUntil(end) is { Ticks: > 0 } left)
        {
            player.Show<IKanturuEventViewPlugIn>(x => x.ShowTimeLimitAsync(left));
        }

        if (this._isTowerOpen)
        {
            this.ShowCount(this._monsterCount);
            return;
        }

        var (monsters, living) = (this._monsterCount, this.LivingPlayers);
        player.Show<IKanturuEventViewPlugIn>(x => x.ShowMonsterUserCountAsync(monsters, living));
    }

    /// <inheritdoc />
    protected override ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        if (killed is not AttackableNpcBase npc)
        {
            return default;
        }

        var kills = this._kills;
        var isDone = false;
        var isCounted = kills?.TryCount(npc.Definition.Number, out isDone) is true;
        if (isDone && kills!.IsLast)
        {
            this.TryDecide(Won);
        }

        try
        {
            this.ShowCountAfterKill(isCounted);
        }
        finally
        {
            // The course only goes on when everybody knows the count, or else the next step could be shown before it.
            if (isDone)
            {
                kills!.Finish();
            }
        }

        return default;
    }

    private static bool IsNightmareEvent(KanturuPhaseDefinition phase) => phase.Kind == KanturuPhaseKind.Nightmare;

    private static short GetNightmareNumber(KanturuPhaseDefinition phase) => phase.Nightmare?.Monster?.Number ?? KanturuEventDefinition.NightmareNumber;

    private static bool WearsPendant(Player player) => player.Attributes?[Stats.MoonstonePendantEquipped] > 0;

    private static string? GetText(string? key) => string.IsNullOrEmpty(key) ? null : PlayerMessage.ResourceManager.GetString(key, PlayerMessage.Culture);

    private bool TryDecide(int outcome) => Interlocked.CompareExchange(ref this._outcome, outcome, Running) == Running;

    private TimeSpan GetTimeUntil(DateTime time) => time > this.Now ? time - this.Now : TimeSpan.Zero;

    private Task PauseAsync(TimeSpan time) => time > TimeSpan.Zero ? this.GameContext.Clock.Delay(time, this.GameEndedToken) : Task.CompletedTask;

    private void ShowCountAfterKill(bool isCounted)
    {
        if (this._isNightmareThere && this.IsWon && !isCounted)
        {
            // The number stays 0 after the victory.
            return;
        }

        if (this._isNightmareThere)
        {
            this.ShowCount(this.CountGuards());
        }
        else if (isCounted)
        {
            this.ShowCount(this._kills?.Missing ?? 0);
        }
    }

    private void ShowText(string? key) => this.ShowGoldenMessage(() => GetText(key));

    private void Enter(KanturuState state, byte detail, DateTime? end = null)
    {
        this._stage = new(state, detail) { End = end };
        this.ShowToAll<IKanturuEventViewPlugIn>(x => x.ShowStateChangeAsync(state, detail));
    }

    private void ShowCount(int monsters)
    {
        this._monsterCount = monsters;
        var living = this.LivingPlayers;
        this.ShowToAll<IKanturuEventViewPlugIn>(x => x.ShowMonsterUserCountAsync(monsters, living));
    }

    private IEnumerable<Monster> GetMonsters() => this.Map.GetObjects().OfType<Monster>().Where(x => x is { IsAlive: true, Kind: CombatantKind.Monster });

    private int CountGuards() => this.GetMonsters().Count(x => x.Definition.Number != this._kills?.Nightmare);

    private async ValueTask RunCourseAsync()
    {
        try
        {
            if (this._isOnlyTower)
            {
                this.OpenBarrier();
                this.RunLater(TowerWaitTime, () =>
                {
                    if (!this._hasVisitor && this.PlayerCount == 0)
                    {
                        this.FinishEvent();
                    }

                    return default;
                });
                await this.KeepTowerOpenAsync().ConfigureAwait(false);
                return;
            }

            if (await this.FightAsync().ConfigureAwait(false))
            {
                await this.WinAsync().ConfigureAwait(false);
                await this.KeepTowerOpenAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The game has ended.
        }
    }

    /// <summary>Lets the players fight through all phases.</summary>
    /// <returns><c>false</c> if the time was too short.</returns>
    private async Task<bool> FightAsync()
    {
        if (this._settings.RequiredItemDurabilityLossInterval > TimeSpan.Zero && this._settings.RequiredItemDurabilityLoss > 0)
        {
            this.StartTicking(this.WearOffAsync, this._settings.RequiredItemDurabilityLossInterval, isNeeded: () => !this._isTowerOpen);
        }

        await this.SpawnAsync(this._settings.IntroSpawnWaveNumber).ConfigureAwait(false);
        this.ShowText(this._settings.IntroMessageKey);
        this.Enter(this._settings.IntroState, this._settings.IntroDetailState);
        await this.PauseAsync(this._settings.IntroDuration).ConfigureAwait(false);
        if (this._settings.MayaAttackInterval > TimeSpan.Zero)
        {
            this._isMayaAwake = true;
            this.StartTicking(this.AttackByMayaAsync, this._settings.MayaAttackInterval, isNeeded: () => this._isMayaAwake);
        }

        List<KanturuPhaseDefinition> phases = [.. this._settings.Phases];
        foreach (var phase in phases)
        {
            if (!await this.RunPhaseAsync(phase, phase == phases[^1]).ConfigureAwait(false))
            {
                return false;
            }
        }

        return this.TryDecide(Won) || this.IsWon;
    }

    private async Task<bool> RunPhaseAsync(KanturuPhaseDefinition phase, bool isLast)
    {
        this._isMayaAwake &= phase.Kind == KanturuPhaseKind.MonsterWave;
        var end = this.GetEnd(phase);
        this.Enter(phase.State, phase.DetailState, end);
        if (end is { } time)
        {
            var left = this.GetTimeUntil(time);
            this.ShowToAll<IKanturuEventViewPlugIn>(x => x.ShowTimeLimitAsync(left));
        }

        await this.PauseAsync(phase.StartDelay).ConfigureAwait(false);
        var kills = new KillCount(phase, isLast && phase.Duration is null);
        this._kills = phase.Kind == KanturuPhaseKind.Transition ? null : kills;
        await this.SpawnAsync(phase.SpawnWaveNumber).ConfigureAwait(false);
        switch (phase.Kind)
        {
            case KanturuPhaseKind.MonsterWave:
                this.ShowCount(kills.Missing);
                break;
            case KanturuPhaseKind.Nightmare:
                await this.BeginNightmareAsync(phase, phase.Nightmare ?? new(), end).ConfigureAwait(false);
                break;
            default:
                // There are no monsters.
                break;
        }

        this.ShowText(phase.StartMessageKey);
        if (phase.Kind == KanturuPhaseKind.Transition)
        {
            await this.MoveOnAsync(phase.Transition ?? new()).ConfigureAwait(false);
        }
        else if (phase.Duration is { } duration)
        {
            await this.PauseAsync(duration).ConfigureAwait(false);
        }
        else if (!await this.WaitForKillsAsync(kills, end).ConfigureAwait(false))
        {
            return false;
        }

        if (isLast)
        {
            this.ShowText(phase.CompletedMessageKey);
            return true;
        }

        this._kills = null;
        if (phase.StandbyDuration > TimeSpan.Zero)
        {
            this._isStandby = true;
            this.Enter(KanturuState.MayaBattle, 0);
        }

        this.ShowText(phase.CompletedMessageKey);
        await this.PauseAsync(phase.StandbyDuration).ConfigureAwait(false);
        this._isStandby = false;
        return true;
    }

    /// <summary>Gets the end of the time for a phase. The clock of a group begins with its first phase.</summary>
    private DateTime? GetEnd(KanturuPhaseDefinition phase)
    {
        if (phase.TimeLimitGroup is { } group && this._groupEnds.TryGetValue(group, out var known))
        {
            return known;
        }

        if (phase.TimeLimit is not { } limit)
        {
            return null;
        }

        var end = this.Now + limit;
        if (phase.TimeLimitGroup is { } newGroup)
        {
            this._groupEnds[newGroup] = end;
        }

        return end;
    }

    private async ValueTask SpawnAsync(byte? wave)
    {
        if (wave is not { } number)
        {
            return;
        }

        await this.RunLoggedAsync(() => this.GameContext.MapInitializer.InitializeNpcsOnWaveStartAsync(this.Map, this, number)).ConfigureAwait(false);
    }

    /// <returns><c>false</c> if the time was too short. If both come together, the kill counts.</returns>
    private async Task<bool> WaitForKillsAsync(KillCount kills, DateTime? end)
    {
#pragma warning disable VSTHRD003 // It doesn't need any thread.
        if (end is not { } limit)
        {
            await kills.Done.WaitAsync(this.GameEndedToken).ConfigureAwait(false);
            return true;
        }

        if (!kills.Done.IsCompleted && this.GetTimeUntil(limit) is { Ticks: > 0 } left)
        {
            using var isDone = CancellationTokenSource.CreateLinkedTokenSource(this.GameEndedToken);
            await Task.WhenAny(kills.Done, this.GameContext.Clock.Delay(left, isDone.Token)).ConfigureAwait(false);
#pragma warning restore VSTHRD003
            await isDone.CancelAsync().ConfigureAwait(false);
        }

        if (kills.Done.IsCompleted)
        {
            return true;
        }

        this.GameEndedToken.ThrowIfCancellationRequested();
        return !this.TryDecide(Lost);
    }

    /// <summary>Brings all players to the Nightmare.</summary>
    /// <remarks>Each of them is told the own place on the same map, like after a gate which has refused.</remarks>
    private async Task MoveOnAsync(KanturuTransitionDefinition way)
    {
        await this.PauseAsync(way.CinematicDuration).ConfigureAwait(false);
        var place = new Point(way.EntryPointX, way.EntryPointY);
        foreach (var player in this.Players.Where(x => x.CurrentMap == this.Map && x.IsAlive))
        {
            await this.RunLoggedAsync(() => player.MoveAsync(place)).ConfigureAwait(false);
        }

        await this.PauseAsync(way.WarpAnimationDelay).ConfigureAwait(false);
        this.ShowToAll<IMapChangePlugIn>(x => x.MapChangeFailedAsync());
    }

    private async Task BeginNightmareAsync(KanturuPhaseDefinition phase, KanturuNightmareDefinition settings, DateTime? end)
    {
        var boss = await this.FindNightmareAsync(GetNightmareNumber(phase), settings).ConfigureAwait(false);
        this._isNightmareThere = true;
        if (boss is null)
        {
            this.Map.Logger.LogWarning("The Nightmare {Number} of the phase {Phase} hasn't come.", GetNightmareNumber(phase), phase.Name);
            this.ShowCount(this.CountGuards());
            return;
        }

        this.Enter(phase.State, settings.BattleDetailState, end);
        this.ShowCount(this.CountGuards());
        if (settings.HealthCheckInterval > TimeSpan.Zero)
        {
            this.StartTicking(() => this.CheckHealthAsync(boss, settings), settings.HealthCheckInterval, isNeeded: () => boss.IsAlive);
        }

        if (settings.SpecialAttackInterval > TimeSpan.Zero)
        {
            this.StartTicking(() => this.ShowSpecialAttackAsync(boss, settings.SpecialAttackSkillNumber), settings.SpecialAttackInterval, isNeeded: () => boss.IsAlive);
        }
    }

    private async Task<Monster?> FindNightmareAsync(short number, KanturuNightmareDefinition settings)
    {
        var end = this.Now + settings.SpawnTimeout;
        while (true)
        {
            var boss = this.GetMonsters().FirstOrDefault(x => x.Definition.Number == number);
            var left = this.GetTimeUntil(end);
            if (boss is not null || left <= TimeSpan.Zero || this._kills is { Done.IsCompleted: true })
            {
                return boss;
            }

            await this.PauseAsync(settings.HealthCheckInterval > TimeSpan.Zero && settings.HealthCheckInterval < left ? settings.HealthCheckInterval : left).ConfigureAwait(false);
        }
    }

    /// <summary>Only an animation. The damage comes from the usual attacks.</summary>
    private ValueTask ShowSpecialAttackAsync(Monster boss, short skill)
    {
        if (!this._isNightmareFleeing)
        {
            this.ShowToAll<IShowSkillAnimationPlugIn>(x => x.ShowSkillAnimationAsync(boss, null, skill, true));
        }

        return default;
    }

    /// <summary>Lets the Nightmare flee if its health has passed a limit. Of several, only the lowest counts, and none counts twice.</summary>
    private ValueTask CheckHealthAsync(Monster boss, KanturuNightmareDefinition settings)
    {
        var percentage = 100f * boss.CurrentHealth / Math.Max(1, boss.Attributes[Stats.MaximumHealth]);
        if (this._isNightmareFleeing
            || settings.HpPhases.Where(x => percentage < x.HealthPercentage && x.HealthPercentage < this._lowestLimit).MinBy(x => x.HealthPercentage) is not { } phase)
        {
            return default;
        }

        this._lowestLimit = phase.HealthPercentage;
        this._isNightmareFleeing = true;
        this.RunLater(settings.TeleportDelay, async () =>
        {
            try
            {
                if (!boss.IsAlive)
                {
                    return;
                }

                await boss.MoveAsync(new(phase.TeleportTargetX, phase.TeleportTargetY)).ConfigureAwait(false);
                await this.SpawnAsync(phase.SummonWaveNumber).ConfigureAwait(false);
                this.ShowCount(this.CountGuards());
                this.ShowText(phase.MessageKey);
            }
            finally
            {
                this._isNightmareFleeing = false;
            }
        });
        return default;
    }

    /// <summary>Lets Maya attack everybody on the map. Whoever wears no pendant doesn't survive it.</summary>
    private async ValueTask AttackByMayaAsync()
    {
        // A round in a pause also counts for the change of the pictures.
        var isStorm = !this._isStoneRainNext;
        this._isStoneRainNext = isStorm;
        if (this._isStandby)
        {
            return;
        }

        this.ShowToAll<IKanturuEventViewPlugIn>(x => x.ShowMayaWideAreaAttackAsync(isStorm));
        if (this.GetMonsters().MinBy(x => x.Definition.Number is MayaLeftHand or MayaRightHand ? 0 : 1) is not { } attacker)
        {
            return;
        }

        foreach (var player in this.Players.Where(x => x.CurrentMap == this.Map && x.IsAlive))
        {
            await attacker.HitWithoutSkillAsync(player).ConfigureAwait(false);
            if (player.IsAlive && !WearsPendant(player))
            {
                await player.TakeHitAsync(new(new HitInfo(DeadlyDamage, 0, DamageAttributes.Undefined)), attacker).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Wears off what the map requires.</summary>
    private async ValueTask WearOffAsync()
    {
        var required = this.Map.Definition.MapRequirements.Select(x => x.Attribute).ToHashSet();
        foreach (var player in this.Players.Where(x => x.CurrentMap == this.Map && x.IsAlive))
        {
            foreach (var item in player.Inventory?.EquippedItems.Where(x => x.Definition?.BasePowerUpAttributes.Any(y => required.Contains(y.TargetAttribute)) is true).ToList() ?? [])
            {
                await this.RunLoggedAsync(() => this.WearOffAsync(player, item)).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask WearOffAsync(Player player, Item item)
    {
        var isBroken = false;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            // The player can just have taken it off.
            if (player.Inventory?.EquippedItems.Contains(item) is not true)
            {
                return;
            }

            player.WearOff(item, this._settings.RequiredItemDurabilityLoss);
            var slot = item.ItemSlot;
            if (item.Durability > 0 || !await player.TryUseUpAsync(item).ConfigureAwait(false))
            {
                return;
            }

            isBroken = true;
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            var definition = item.Definition;
            if (GetText(this._settings.RequiredItemDestroyedMessageKey) is not null)
            {
                player.ShowMessage(() => string.Format(PlayerMessage.Culture, GetText(this._settings.RequiredItemDestroyedMessageKey)!, definition?.Name));
            }
        }).ConfigureAwait(false);
        if (isBroken)
        {
            await this.SendAwayAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>Opens the tower. Its end is stored first, so that it survives a crash.</summary>
    private async Task WinAsync()
    {
        var duration = start?.TowerOpenDuration ?? this._settings.TowerOfRefinementDuration;
        this._towerEnd = this.Now + duration;
        if (start is not null)
        {
            await this.RunLoggedAsync(() => start.SetTowerEndAsync(this.GameContext, this._towerEnd)).ConfigureAwait(false);
        }

        this.ShowText(this._settings.BarrierOpeningMessageKey);
        this.ShowCount(0);
        this.Enter(KanturuState.NightmareBattle, 4);
        await this.PauseAsync(this._settings.VictoryCinematicDuration).ConfigureAwait(false);
        this.ShowToAll<IKanturuEventViewPlugIn>(x => x.ShowBattleResultAsync(true));
        this.Enter(KanturuState.Tower, 1);
        this._isTowerOpen = true;
        this.OpenBarrier();
        this.ShowText(this._settings.VictoryMessageKey);
        this.ShowText(this._settings.TowerConqueredMessageKey);
    }

    private void OpenBarrier() => this.ChangeTerrain(
    [
        .. this._settings.BarrierAreas.Select(x => new MiniGameTerrainChange
        {
            TerrainAttribute = TerrainAttributeType.NoGround, SetTerrainAttribute = false, IsClientUpdateRequired = true, StartX = x.StartX, StartY = x.StartY, EndX = x.EndX, EndY = x.EndY,
        }),
    ]);

    /// <summary>Waits until the time of the tower is over.</summary>
    /// <remarks>Without enough time for the warning, there is none.</remarks>
    private async Task KeepTowerOpenAsync()
    {
        var left = this.GetTimeUntil(this._towerEnd);
        var warning = this._settings.TowerClosingWarningOffset;
        if (warning > TimeSpan.Zero && left > warning)
        {
            await this.PauseAsync(left - warning).ConfigureAwait(false);
            this.ShowText(this._settings.TowerClosingWarningMessageKey);
        }

        await this.PauseAsync(this.GetTimeUntil(this._towerEnd)).ConfigureAwait(false);
        this._isTowerOpen = false;
        this.Enter(KanturuState.Tower, 2);
        this.ShowText(this._settings.TowerClosedMessageKey);
        this.Enter(KanturuState.Tower, 3);
        if (start?.TowerEnd == this._towerEnd)
        {
            await start.SetTowerEndAsync(this.GameContext, null).ConfigureAwait(false);
        }
    }

    private sealed record Stage(KanturuState State, byte Detail)
    {
        /// <summary>Gets the end of the time limit which the players see.</summary>
        public DateTime? End { get; init; }
    }

    /// <summary>Counts the kills of a phase.</summary>
    private sealed class KillCount
    {
        private readonly HashSet<short> _numbers;
        private readonly int _target;
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _kills;

        public KillCount(KanturuPhaseDefinition phase, bool isLast)
        {
            this._numbers = [.. phase.CountedMonsters.Select(x => x.Number)];
            this._target = phase.KillTarget;
            this.IsLast = isLast;
            if (IsNightmareEvent(phase))
            {
                this.Nightmare = GetNightmareNumber(phase);
                if (this._numbers.Count == 0)
                {
                    this._numbers.Add(this.Nightmare.Value);
                }
            }

            if (this._target <= 0)
            {
                this._done.SetResult();
            }
        }

        public bool IsLast { get; }

        public short? Nightmare { get; }

        public Task Done => this._done.Task;

        public int Missing => Math.Max(0, this._target - Volatile.Read(ref this._kills));

        /// <summary>Counts a kill. Whoever makes it the last one has to call <see cref="Finish"/>.</summary>
        public bool TryCount(short number, out bool isDone)
        {
            isDone = false;
            if (!this._numbers.Contains(number))
            {
                return false;
            }

            isDone = Interlocked.Increment(ref this._kills) == this._target;
            return true;
        }

        public void Finish() => this._done.TrySetResult();
    }
}
