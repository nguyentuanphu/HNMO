// <copyright file="AttackableNpcBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// An abstract base class for an <see cref="IAttackable"/> <see cref="NonPlayerCharacter"/>.
/// </summary>
public abstract class AttackableNpcBase : NonPlayerCharacter, IAttackable
{
    private const byte MaximumDropDistance = 2;
    private const short IceSkillNumber = 7;

    private readonly IEventStateProvider? _eventStateProvider;
    private readonly IDropGenerator _dropGenerator;
    private readonly PlugInManager _plugInManager;
    private readonly Lock _damageLock = new();
    private readonly Dictionary<Player, long> _damageByPlayer = new();

    private readonly NpcHealth _health = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="AttackableNpcBase" /> class.
    /// </summary>
    /// <param name="spawnInfo">The spawn information.</param>
    /// <param name="stats">The stats.</param>
    /// <param name="map">The map.</param>
    /// <param name="eventStateProvider">The event state provider.</param>
    /// <param name="dropGenerator">The drop generator.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    protected AttackableNpcBase(MonsterSpawnArea spawnInfo, MonsterDefinition stats, GameMap map, IEventStateProvider? eventStateProvider, IDropGenerator dropGenerator, PlugInManager plugInManager)
        : base(spawnInfo, stats, map)
    {
        this._eventStateProvider = eventStateProvider;
        this._dropGenerator = dropGenerator;
        this._plugInManager = plugInManager;
        this.MagicEffectList = new MagicEffectsList(this);
        this.Attributes = new MonsterAttributeHolder(this);
    }

    /// <summary>
    /// Occurs when this instance died.
    /// </summary>
    public event EventHandler<DeathInformation>? Died;

    /// <inheritdoc />
    public IAttributeSystem Attributes { get; }

    /// <inheritdoc />
    public MagicEffectsList MagicEffectList { get; }

    /// <inheritdoc />
    public bool IsAlive => this._health.IsAlive;

    /// <summary>
    /// Gets a value indicating whether this <see cref="IAttackable" /> is currently teleporting and can't be directly targeted.
    /// It can still receive damage, if the teleport target coordinates are within an target skill area for area attacks.
    /// </summary>
    /// <value>
    ///   <c>true</c> if teleporting; otherwise, <c>false</c>.
    /// </value>
    /// <remarks>Teleporting for monsters or npcs is not implemented yet.</remarks>
    public bool IsTeleporting => false;

    /// <inheritdoc />
    public DeathInformation? LastDeath { get; protected set; }

    /// <inheritdoc/>
    public override Point Position
    {
        get => base.Position;
        set
        {
            if (base.Position != value)
            {
                base.Position = value;
                this._plugInManager?.GetPlugInPoint<IAttackableMovedPlugIn>()?.AttackableMoved(this);
            }
        }
    }

    /// <summary>
    /// Gets or sets the current health.
    /// </summary>
    /// <remarks>An assignment can't revive a dead NPC; only <see cref="Initialize"/> starts a new life.</remarks>
    public int Health
    {
        get => this._health.Value;
        set => this._health.Assign(value);
    }

    /// <summary>Gets the plug-in manager for this NPC's game context.</summary>
    internal PlugInManager? PlugInManager => this._plugInManager;

    private bool ShouldRespawn => this.SpawnArea.SpawnTrigger == SpawnTrigger.Automatic
                                  || (this.SpawnArea.SpawnTrigger == SpawnTrigger.AutomaticDuringEvent && (this._eventStateProvider?.IsEventRunning ?? false))
                                  || (this.SpawnArea.SpawnTrigger == SpawnTrigger.AutomaticDuringWave && (this._eventStateProvider?.IsSpawnWaveActive(this.SpawnArea.WaveNumber) ?? false));

    /// <inheritdoc />
    public async ValueTask<HitInfo?> AttackByAsync(IAttacker attacker, SkillEntry? skill, bool isCombo, double damageFactor = 1.0, bool? isFinalStreakHit = null)
    {
        if (this.Definition.ObjectKind == NpcObjectKind.Guard
            || this.IsAttackBlockedBySafezone(attacker)
            || !this.CanBeAttackedBy(attacker))
        {
            return null;
        }

        if (attacker is Player player_
            && Rand.NextRandomBool(attacker.Attributes[Stats.CrystalSwordIceChance])
            && player_.GameContext.Configuration.Skills.FirstOrDefault(s => s.Number == IceSkillNumber) is { } ice)
        {
            skill = new SkillEntry { Skill = ice };
        }

        if (this is Monster monster && attacker is Player { Party: not null } partyMember)
        {
            partyMember.RememberAttackedMonster(monster);
        }

        var hitInfo = await attacker.CalculateDamageAsync(this, skill, isCombo, damageFactor).ConfigureAwait(false);

        if (skill?.Skill is not { } attackSkill || attackSkill.DamageType != DamageType.Fenrir)
        {
            attacker.ApplyAmmunitionConsumption(hitInfo);
        }

        await this.HitAsync(hitInfo, attacker, skill?.Skill, isFinalStreakHit).ConfigureAwait(false);

        if (hitInfo.HealthDamage > 0)
        {
            if (this.Attributes[Stats.IsFrozen] > 0)
            {
                await this.MagicEffectList.ShortenEffectsProducingSpecificStatAsync(Stats.IsFrozen, 1).ConfigureAwait(false);
            }

            if (this.Attributes[Stats.IsAsleep] > 0)
            {
                await this.MagicEffectList.ClearAllEffectsProducingSpecificStatAsync(Stats.IsAsleep).ConfigureAwait(false);
            }

            if (attacker is Player player)
            {
                await player.AfterHitTargetAsync(this.Attributes[Stats.DefensePvm], skill?.Skill?.DamageType).ConfigureAwait(false);

                if (this.IsAlive && Rand.NextRandomBool(player.Attributes![Stats.MaceMasteryStunChance]))
                {
                    await player.ApplyMaceMasteryStunEffectAsync(this).ConfigureAwait(false);
                }
            }

            if (attacker as IPlayerSurrogate is { } playerSurrogate)
            {
                await playerSurrogate.Owner.DecreaseRavenDurabilityAfterHitAsync(hitInfo.TotalDamage).ConfigureAwait(false);
            }
        }

        return hitInfo;
    }

    /// <inheritdoc />
    public abstract ValueTask ReflectDamageAsync(IAttacker reflector, uint damage);

    /// <inheritdoc />
    public abstract ValueTask ApplyPoisonDamageAsync(IAttacker initialAttacker, uint damage);

    /// <inheritdoc />
    public abstract ValueTask ApplyBleedingDamageAsync(IAttacker initialAttacker, uint damage);

    /// <inheritdoc/>
    public ValueTask KillInstantlyAsync()
    {
        throw new NotImplementedException();
    }

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();
        this._health.Initialize(this.SpawnArea.MaximumHealthOverride ?? (int)this.Attributes[Stats.MaximumHealth]);
    }

    /// <summary>
    /// Gives health back, up to the maximum health. A dead instance gets nothing.
    /// </summary>
    /// <param name="amount">The amount of health.</param>
    /// <returns>The restored health.</returns>
    public int RestoreHealth(int amount)
    {
        return this.RestoreHealth(amount, this.SpawnArea.MaximumHealthOverride ?? (int)this.Attributes[Stats.MaximumHealth]);
    }

    /// <summary>
    /// Reloads the attributes from the <see cref="NonPlayerCharacter.Definition"/>, so that changes
    /// to the monster definition take effect on this already spawned instance.
    /// </summary>
    public void ReloadAttributes()
    {
        (this.Attributes as MonsterAttributeHolder)?.ApplyChanges();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool managed)
    {
        if (managed)
        {
            this.Died = null;
            this._health.Kill();
            lock (this._damageLock)
            {
                this._damageByPlayer.Clear();
            }
        }

        base.Dispose(managed);
    }

    /// <summary>
    /// Called when the object is removed from the map.
    /// </summary>
    protected virtual void OnRemoveFromMap()
    {
        // can be overwritten to do additional stuff.
    }

    /// <summary>
    /// Hits this instance with the specified hit information.
    /// </summary>
    /// <param name="hitInfo">The hit information.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="isFinalStreakHit">
    ///     Not <c>null</c> when it's a rage fighter multiple hit skill:
    ///     <c>true</c>, if it's the final hit;
    ///     <c>false</c>, for other hits.
    /// </param>
    protected async ValueTask HitAsync(HitInfo hitInfo, IAttacker attacker, Skill? skill, bool? isFinalStreakHit = null)
    {
        var outcome = this._health.ApplyDamage(hitInfo.TotalDamage);
        if (outcome == NpcHealth.DamageOutcome.AlreadyDead)
        {
            return;
        }

        var killed = outcome == NpcHealth.DamageOutcome.Lethal;
        if (hitInfo.TotalDamage > 0)
        {
            this.RegisterHit(attacker);
        }

        var player = this.GetHitNotificationTarget(attacker);
        if (player is not null)
        {
            var dealtDamage = (long)hitInfo.HealthDamage + hitInfo.ShieldDamage;
            if (dealtDamage > 0)
            {
                lock (this._damageLock)
                {
                    this._damageByPlayer[player] = this._damageByPlayer.GetValueOrDefault(player) + dealtDamage;
                }
            }

            if (isFinalStreakHit.HasValue)
            {
                hitInfo.Attributes |= DamageAttributes.RageFighterStreakHit;

                if (isFinalStreakHit.Value || killed)
                {
                    hitInfo.Attributes |= DamageAttributes.RageFighterStreakFinalHit;
                }
            }

            await player.ShowHitAsync(this, hitInfo).ConfigureAwait(false);
            player.GameContext.PlugInManager.GetPlugInPoint<IAttackableGotHitPlugIn>()?.AttackableGotHit(this, attacker, hitInfo);
        }

        if (killed)
        {
            this.LastDeath = new DeathInformation(attacker.Id, attacker.GetName(), hitInfo, skill?.Number ?? 0);
            await this.OnDeathAsync(attacker).ConfigureAwait(false);
            this.Died?.Invoke(this, this.LastDeath);
            if (!this.ShouldRespawn)
            {
                await this.RemoveFromMapAndDisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Gets the target of a hit notification.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <returns>The target player of a hit notification.</returns>
    protected virtual Player? GetHitNotificationTarget(IAttacker attacker)
    {
        return attacker as Player ?? (attacker as IPlayerSurrogate)?.Owner;
    }

    /// <summary>
    /// Determines whether the specified attacker may attack this NPC.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <returns><see langword="true"/> when the attack is allowed; otherwise, <see langword="false"/>.</returns>
    protected virtual bool CanBeAttackedBy(IAttacker attacker) => true;

    /// <summary>
    /// Registers the hit.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    protected virtual void RegisterHit(IAttacker attacker)
    {
        // can be overwritten
    }

    /// <summary>
    /// Restores health without exceeding the specified maximum or reviving a dead NPC.
    /// </summary>
    /// <param name="amount">The maximum amount of health to restore.</param>
    /// <param name="maximumHealth">The maximum health after the restoration.</param>
    /// <returns>The restored health.</returns>
    protected int RestoreHealth(int amount, int maximumHealth)
    {
        var restoredHealth = this._health.Restore(amount, maximumHealth);
        if (restoredHealth > 0 && this.Health >= maximumHealth)
        {
            lock (this._damageLock)
            {
                this._damageByPlayer.Clear();
            }
        }

        return restoredHealth;
    }

    /// <summary>
    /// Called when this instance died.
    /// </summary>
    /// <param name="attacker">The attacker which killed this instance.</param>
    protected virtual async ValueTask OnDeathAsync(IAttacker attacker)
    {
        List<KeyValuePair<Player, long>> damagers;
        lock (this._damageLock)
        {
            damagers = this._damageByPlayer
                .Where(kv => kv.Value > 0 && kv.Key.SelectedCharacter is not null && kv.Key.CurrentMap == this.CurrentMap)
                .ToList();
            this._damageByPlayer.Clear();
        }

        if (this.ShouldRespawn)
        {
            // The killer's logger: a respawn that fails would otherwise leave the monster gone without a trace.
            var killerPlayer = this.GetHitNotificationTarget(attacker);
            var logger = killerPlayer?.Logger;
            var baseRespawnDelay = this.Definition.Number == 412
                ? (this.CurrentMap?.DarkElf412RespawnDelay ?? this.Definition.RespawnDelay)
                : this.Definition.RespawnDelay;
            var mapScaledDelay = PlugIns.GameplayRules.MapRulesPlugIn.ScaleDelay(this.CurrentMap, baseRespawnDelay, TestModeGameSpeed.MinimumRespawnDelay);
            _ = DetachedTask.Run(async () =>
            {
                try
                {
                    await Task.Delay(TestModeGameSpeed.Scale(this.CurrentMap, mapScaledDelay, TestModeGameSpeed.MinimumRespawnDelay)).ConfigureAwait(false);
                    await this.RespawnAsync(logger).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Respawning {Npc} failed.", this);
                }
            });
        }

        await this.ForEachWorldObserverAsync<IObjectGotKilledPlugIn>(p => p.ObjectGotKilledAsync(this, attacker), true).ConfigureAwait(false);

        var player = this.GetHitNotificationTarget(attacker);
        if (player is { })
        {
            var aiConfig = MonsterAiPlugIn.For(this._plugInManager);
            var dropOwner = aiConfig.DropToTopDamageDealer && damagers.Count > 0
                ? damagers.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key == player).First().Key
                : player;

            IReadOnlyList<ExperienceShare> experienceShares;
            if (aiConfig.SplitExpByDamage && damagers.Count > 1)
            {
                var totalDamage = damagers.Sum(kv => kv.Value);
                var shares = new List<ExperienceShare>(damagers.Count);
                foreach (var group in damagers.GroupBy(kv => (object?)kv.Key.Party ?? kv.Key))
                {
                    var groupDamage = group.Sum(kv => kv.Value);
                    var share = GetDamageExperienceShare(groupDamage, totalDamage);
                    if (group.Key is Party party)
                    {
                        var rep = group.OrderByDescending(kv => kv.Value).First().Key;
                        shares.AddRange(await party.DistributeExperienceAfterKillAsync(this, rep, share).ConfigureAwait(false));
                    }
                    else if (group.Key is Player soloPlayer)
                    {
                        shares.Add(new ExperienceShare(soloPlayer, await soloPlayer.AddExpAfterKillAsync(this, share).ConfigureAwait(false)));
                    }
                }

                experienceShares = shares;
            }
            else
            {
                experienceShares = player.Party is { } party
                    ? await party.DistributeExperienceAfterKillAsync(this, player).ConfigureAwait(false)
                    : [new ExperienceShare(player, await player.AddExpAfterKillAsync(this).ConfigureAwait(false))];
            }

            if (attacker == player)
            {
                await player.AfterKilledMonsterAsync().ConfigureAwait(false);
            }

            if (player.GameContext.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>() is { } plugInPoint)
            {
                await plugInPoint.AttackableGotKilledAsync(this, attacker).ConfigureAwait(false);
            }

            if (!this.IsSummonedMonster && player.SelectedCharacter is { } selectedCharacter)
            {
                if (selectedCharacter.State > HeroState.Normal)
                {
                    // An outlaw can clear its points faster by hunting monsters, on any map:
                    // half of the level of the killed monster is subtracted, and the stage follows the total.
                    await player.RemoveOutlawPointsAsync(OutlawPoints.GetMonsterKillPoints((int)this.Attributes[Stats.Level])).ConfigureAwait(false);
                }

                if (this.CurrentMap is { } dropMap)
                {
                    _ = this.DropItemDelayedAsync(dropOwner, experienceShares, dropMap); // don't wait for completion.
                    if (aiConfig.BossDamageRewardEnabled && aiConfig.BossDamageRewardCoins > 0)
                    {
                        var killId = Guid.NewGuid();
                        var bossPosition = this.Position;
                        _ = DetachedTask.Run(async () =>
                        {
                            try
                            {
                                await PlugIns.GameplayRules.MonsterAiPlugIn.AwardBossDamageRewardsAsync(
                                    this,
                                    player,
                                    dropMap,
                                    bossPosition,
                                    damagers,
                                    aiConfig,
                                    killId).ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                player.Logger.LogWarning(ex, "Awarding boss damage rewards for {Npc} failed.", this);
                            }
                        });
                    }
                }
            }
        }
    }

    /// <summary>Gets the proportion of a monster kill's experience assigned to one damage group.</summary>
    /// <param name="groupDamage">The damage accumulated by a player or party.</param>
    /// <param name="totalDamage">The damage accumulated by all players and parties.</param>
    /// <returns>The share before eligibility, server rates, and party modifiers.</returns>
    public static double GetDamageExperienceShare(long groupDamage, long totalDamage)
        => groupDamage / (double)Math.Max(1L, totalDamage);

    private async ValueTask RemoveFromMapAndDisposeAsync()
    {
        await this.CurrentMap.RemoveAsync(this).ConfigureAwait(false);
        this.Dispose();
        this.OnRemoveFromMap();
    }

    /// <summary>
    /// Respawns this instance on the map.
    /// </summary>
    private async ValueTask RespawnAsync(ILogger? logger)
    {
        try
        {
            lock (this._damageLock)
            {
                this._damageByPlayer.Clear();
            }

            if (this.IsDisposed || this.IsDisposing)
            {
                // It got disposed while waiting for the respawn, e.g. because its spawn area was removed.
                return;
            }

            if (!this.ShouldRespawn)
            {
                await this.RemoveFromMapAndDisposeAsync().ConfigureAwait(false);
                return;
            }

            this.Initialize();
            await this.CurrentMap.RespawnAsync(this).ConfigureAwait(false);
            this.OnSpawn();
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Respawning {Npc} failed.", this);
        }
    }

    /// <summary>
    /// Determines whether killing monsters gives zen in the mini game the killer takes part in.
    /// Like in classic MU, the monsters of Devil Square and Chaos Castle give no zen at all; the
    /// other mini games (e.g. Blood Castle) keep their zen.
    /// </summary>
    /// <param name="miniGameType">The type of the mini game of the killer, or <c>null</c> outside of mini games.</param>
    /// <returns><c>true</c>, if the kill gives zen; otherwise, <c>false</c>.</returns>
    internal static bool GivesMoneyForKills(DataModel.Configuration.MiniGameType? miniGameType)
        => miniGameType is not (DataModel.Configuration.MiniGameType.DevilSquare or DataModel.Configuration.MiniGameType.ChaosCastle);

    private async ValueTask HandleMoneyDropAsync(uint amount, Player killer, IReadOnlyList<ExperienceShare> experienceShares, GameMap map)
    {
        if (!GivesMoneyForKills(killer.CurrentMiniGame?.Definition.Type))
        {
            return;
        }

        // Each player gets the part of the money which matches the experience they gained from the kill,
        // so that money follows the same distribution as the experience it is derived from.
        var shares = MoneyDistribution.CreateShares(amount, experienceShares);

        // Inside a mini game (e.g. Blood Castle) the money is not dropped, but paid directly.
        var shouldDropMoney = killer.GameContext.Configuration.ShouldDropMoney && killer.CurrentMiniGame is null;
        if (!shouldDropMoney)
        {
            if (killer.Party is { } party)
            {
                await party.DistributeMoneyAfterKillAsync(this, killer, shares).ConfigureAwait(false);
            }
            else
            {
                _ = MoneyDistribution.TryPay(killer, amount);
            }

            return;
        }

        var droppedMoney = new DroppedMoney(amount, this.Position, map, shares);
        await map.AddAsync(droppedMoney).ConfigureAwait(false);
        await killer.GameContext.PlugInManager.NotifyPlugInsAsync<IMonsterMoneyDroppedPlugIn>(
            p => p.MonsterMoneyDroppedAsync(this, killer, droppedMoney),
            killer.Logger).ConfigureAwait(false);
    }

    private async ValueTask DropItemAsync(IReadOnlyList<ExperienceShare> experienceShares, Player killer, GameMap map)
    {
        var exp = 0;
        foreach (var share in experienceShares)
        {
            exp += share.Experience;
        }

        // The zen of a kill follows the experience of the kill, but not the server's experience rate: with a rate of
        // 1000 every kill dropped 1000 times the zen. The zen multipliers (rate tuning, map rules) scale the zen.
        var moneyExperience = KillMoney.ExperienceForMoney(exp, killer.GameContext.ExperienceRate);
        var (generatedItems, droppedMoney) = this._dropGenerator is DefaultDropGenerator defaultDropGenerator
            ? await defaultDropGenerator.GenerateItemDropsAsync(this.Definition, moneyExperience, killer, map.Definition).ConfigureAwait(false)
            : await this._dropGenerator.GenerateItemDropsAsync(this.Definition, moneyExperience, killer).ConfigureAwait(false);
        if (droppedMoney > 0)
        {
            await this.HandleMoneyDropAsync(droppedMoney.Value, killer, experienceShares, map).ConfigureAwait(false);
        }

        var firstItem = !droppedMoney.HasValue;
        var plugInPoint = killer.GameContext.PlugInManager.GetPlugInPoint<IMonsterItemDropPlugIn>();
        var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(killer.GameContext);
        foreach (var item in generatedItems)
        {
            if (plugInPoint is not null)
            {
                var eventArgs = new CancelEventArgs();
                plugInPoint.ItemDropping(this, killer, item, eventArgs);
                if (eventArgs.Cancel)
                {
                    continue;
                }
            }

            Point dropCoordinates;
            if (firstItem)
            {
                dropCoordinates = this.Position;
                firstItem = false;
            }
            else
            {
                dropCoordinates = map.Terrain.GetRandomCoordinate(this.Position, MaximumDropDistance);
            }

            IEnumerable<object> owners = killer.Party?.PartyList.ToArray() ?? [killer];
            if (activity?.ShouldRecordFloorItem(item) == true)
            {
                item.EnsureSerial();
            }

            ItemTraceHelper.RecordMonsterDrop(
                item,
                this.Definition.Designation.ValueInNeutralLanguage ?? string.Empty,
                map.Definition?.Name.ValueInNeutralLanguage);

            var droppedItem = new DroppedItem(item, dropCoordinates, map, null, owners) { IsMonsterDrop = true };
            await map.AddAsync(droppedItem).ConfigureAwait(false);

            if (IsJewelDrop(item))
            {
                var seasonKey = HNMO.Interfaces.HnmoSeasonInstance.Current;
                var funCfg = LiveReload.QuirksAndFunSettingsStore.Load().FunLucky;
                var policy = DeveloperHub.EvaluateFeaturePolicy();
                if (FunMode.FunLuckyModeService.IsEnabled(seasonKey, policy, funCfg))
                {
                    var luckyResult = FunMode.FunLuckyModeService.Default.TryRollLuckyDouble(
                        seasonKey,
                        policy,
                        funCfg,
                        FunMode.LuckyDoubleTrigger.JewelDrop,
                        item,
                        Rand.NextInt(0, 100),
                        FunMode.FunLuckyModeService.ResolveAccountCapKey(killer));
                    if (luckyResult.Triggered && luckyResult.ClonedItem is { } bonusItem)
                    {
                        var bonusDrop = new DroppedItem(bonusItem, dropCoordinates, map, null, owners) { IsMonsterDrop = true };
                        await map.AddAsync(bonusDrop).ConfigureAwait(false);
                    }
                }
            }
            activity?.RecordLoot(killer, item, $"Monster={this.Definition.Designation.ValueInNeutralLanguage}");
            var trailEventType = this is Monster monster && Bots.BotFairnessRules.IsForbiddenBossOrGoldenMonster(killer.GameContext, this.Definition, monster)
                ? "boss"
                : "drop";
            ItemTrail.PublicItemTrailWriter.RecordEvent(killer, item, trailEventType, $"Monster={this.Definition.Designation.ValueInNeutralLanguage}");
            await killer.GameContext.PlugInManager.NotifyPlugInsAsync<IMonsterItemDroppedPlugIn>(
                p => p.MonsterItemDroppedAsync(this, killer, droppedItem),
                killer.Logger).ConfigureAwait(false);
        }
    }

    private static bool IsJewelDrop(Item item) =>
        item.Definition is { } def
        && ((def.Group == 14 && def.Number is 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44)
            || (def.Group == 12 && def.Number == 15));

    private async ValueTask DropItemDelayedAsync(Player player, IReadOnlyList<ExperienceShare> experienceShares, GameMap map)
    {
        try
        {
            await Task.Delay(1000).ConfigureAwait(false);
            await this.DropItemAsync(experienceShares, player, map).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogDebug(ex, "Dropping an item failed after killing '{this}': {ex}", this, ex);
        }
    }
}
