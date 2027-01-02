// <copyright file="OfflinePlayerMuHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.MiniGames;

/// <summary>
/// Server-side intelligence that drives an <see cref="OfflinePlayer"/> after the real
/// client disconnects. Mirrors the C++ <c>CMuHelper::Work()</c> loop including:
/// <list type="bullet">
///   <item>Basic / conditional / combo skill attack selection</item>
///   <item>Buff application (up to 3 configured buff skills)</item>
///   <item>Heal / drain-life based on HP %</item>
///   <item>Return-to-origin regrouping</item>
///   <item>Item pickup (Zen, Jewels, Excellent, Ancient, and named extra items)</item>
///   <item>Skill and movement animations broadcast to nearby observers</item>
///   <item>Pet control</item>
/// </list>
/// </summary>
public sealed class OfflinePlayerMuHelper : AsyncDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(500);

    private readonly OfflinePlayer _player;

    private readonly CombatHandler _combatHandler;
    private readonly BuffHandler _buffHandler;
    private readonly ItemPickupHandler _itemPickupHandler;
    private readonly MovementHandler _movementHandler;
    private readonly RepairHandler _repairHandler;
    private readonly ZenConsumptionHandler _zenHandler;
    private readonly HealingHandler _healingHandler;
    private readonly PetHandler _petHandler;
    private readonly CancellationTokenSource _cts = new();
    private readonly EventHandler<DeathInformation> _deathHandler;
    private readonly PeriodicTimer _timer = new(TickInterval);

    private Task? _loopTask;

    private bool _isDead;

    private EventHandler? _featureGateHandler;

    private int _stopRequested;
    private int _sellCheckTicks;
    private int _humanLoopCheckTicks;
    private int _returnAfterDeathCount;
    private const int MaxReturnAfterDeathCount = 3;
    private DateTime _lastUsageUtc;
    private DateTimeOffset _sessionStartedUtc;
    private static readonly TimeSpan VaultFullRetryInterval = TimeSpan.FromMinutes(5);
    private MuHelper.AfkSessionTracker? _afkSummaryTracker;
    private bool _reportedLockedVaultForJewels;
    private DateTimeOffset? _vaultFullAtUtc;
    private int _vaultFullJewelCount;
    private (HNMO.DataModel.Configuration.GameMapDefinition Map, byte X, byte Y)? _preEventHuntingSpot;
    private (HNMO.DataModel.Configuration.GameMapDefinition Map, byte X, byte Y)? _savedDeathSpot;

    /// <summary>Gets or sets the time provider for daily usage tracking (tests may override).</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Gets the most recent offline AFK summary delivered when this helper stopped (if enabled).</summary>
    public MuHelper.AfkSessionSummary? LastOfflineSummary { get; private set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflinePlayerMuHelper"/> class.
    /// </summary>
    /// <param name="player">The offline player.</param>
    public OfflinePlayerMuHelper(OfflinePlayer player)
    {
        this._player = player;
        var config = MuHelper.MuHelperFeaturePolicy.WrapForPlayer(player.MuHelperSettings, player);

        this._buffHandler = new BuffHandler(player, config);
        this._healingHandler = new HealingHandler(player, config);
        this._movementHandler = new MovementHandler(player, config);
        this._itemPickupHandler = new ItemPickupHandler(player, config, this._movementHandler)
        {
            RareItemPickedUp = name => this._afkSummaryTracker?.RecordRareDrop(name),
        };
        this._combatHandler = new CombatHandler(player, config, this._movementHandler);
        this._repairHandler = new RepairHandler(player, config);
        this._zenHandler = new ZenConsumptionHandler(player);
        this._petHandler = new PetHandler(player, config);

        if (config is null)
        {
            this._player.Logger.LogDebug("Offline player started for {CharacterName} without a valid auto-play helper configuration.", this._player.Name);
        }
        else
        {
            this._player.Logger.LogDebug("Offline player configuration for {CharacterName}: MuHelperSettings={Settings}.", this._player.Name, config);
        }

        this._deathHandler = (_, e) => this.OnPlayerDied(e);
        this._player.Died += this._deathHandler;
    }

    /// <summary>Starts the AI loop and a separate pet AI.</summary>
    public void Start()
    {
        if (!this._player.RespawnAndContinue && !this._player.IsOffTrade)
        {
            if (!HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:offlevel"))
            {
                this.TriggerStopOfSession(LiveStopReason.Unavailable);
                return;
            }

            this._featureGateHandler = (_, _) =>
            {
                if (!HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:offlevel"))
                {
                    this.TriggerStopOfSession(LiveStopReason.Unavailable);
                }
            };
            HubFeatureGate.Default.FeatureAvailabilityChanged += this._featureGateHandler;

            if (this._player.Account?.IsBot != true)
            {
                var helperConfig = this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelper.MuHelperFeaturePlugIn>()?.Configuration
                                   ?? new MuHelper.MuHelperConfiguration();
                if ((this._player.CurrentMap?.Definition is { } mapDef && !helperConfig.IsMapAllowed(mapDef.Number))
                    || (helperConfig.DailyHoursLimit > 0
                        && MuHelper.MuHelperDailyUsageTracker.GetDailyUsage(this._player, this._player.GameContext.ServerTimeZone, this.Clock.GetUtcNow().UtcDateTime, helperConfig.DailyHoursLimit) >= TimeSpan.FromHours(helperConfig.DailyHoursLimit)))
                {
                    this.TriggerStopOfSession(LiveStopReason.Unavailable);
                    return;
                }

                this._lastUsageUtc = this.Clock.GetUtcNow().UtcDateTime;
            }
        }

        if (MuHelper.HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(this._player, static c => c.OfflineSummary)
            && MuHelper.HumanLoopAutoPlayService.IsCharacterAfkSummaryEnabled(this._player))
        {
            var level = (int)(this._player.Attributes?[Stats.Level] ?? 1);
            var resets = (int)(this._player.Attributes?[Stats.Resets] ?? 0);
            this._afkSummaryTracker = new MuHelper.AfkSessionTracker(DateTimeOffset.UtcNow, level, resets, this._player.Money);
        }

        _ = this._petHandler.InitializeAsync();
        this._loopTask = this.RunLoopAsync(this._cts.Token);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        this._timer.Dispose();
        await this._cts.CancelAsync().ConfigureAwait(false);

        if (this._loopTask is { } loopTask)
        {
            try
            {
                await loopTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                // Expected during shutdown.
            }
            catch (Exception ex)
            {
                this._player.Logger.LogError(ex, "Error in offline player helper loop task for {AccountLoginName}.", this._player.AccountLoginName);
            }
        }

        await this._petHandler.StopAsync().ConfigureAwait(false);
        if (this._player.Account?.IsBot != true && !this._player.IsOffTrade)
        {
            var helperConfig = this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelper.MuHelperFeaturePlugIn>()?.Configuration
                               ?? new MuHelper.MuHelperConfiguration();
            MuHelper.MuHelperDailyUsageTracker.FlushUsage(
                this._player,
                this._player.GameContext.ServerTimeZone,
                helperConfig.DailyHoursLimit,
                ref this._lastUsageUtc,
                this.Clock.GetUtcNow().UtcDateTime);
        }

        if (MuHelper.HumanLoopAutoPlayService.IsCharacterAfkSummaryEnabled(this._player)
            && MuHelper.HumanLoopAutoPlayService.BuildLiveOfflineSummary(this._player, this._afkSummaryTracker, DateTimeOffset.UtcNow) is { } summary)
        {
            this.LastOfflineSummary = summary;
            await MuHelper.HumanLoopAutoPlayService.SavePendingOfflineSummaryAsync(this._player, summary).ConfigureAwait(false);
        }

        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (this._featureGateHandler is { } handler)
            {
                HubFeatureGate.Default.FeatureAvailabilityChanged -= handler;
                this._featureGateHandler = null;
            }

            this._player.Died -= this._deathHandler;
            this._cts.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Ends the session, once, outside of the tick: the end waits until the tick loop is done, so a tick which waits for the end never finishes.
    /// </summary>
    /// <param name="reason">The reason which the player is told.</param>
    private void TriggerStopOfSession(LiveStopReason reason)
    {
        if (Interlocked.CompareExchange(ref this._stopRequested, 1, 0) != 0)
        {
            return;
        }

        this._player.LiveSessionTracker.StopReason = reason;
        _ = DetachedTask.Run(this.StopSessionAsync);
    }

    private async Task StopSessionAsync()
    {
        try
        {
            if (this._player.AccountLoginName is { Length: > 0 } loginName)
            {
                await this._player.GameContext.OfflinePlayerManager.StopAsync(loginName).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._player.Logger.LogWarning(ex, "Error stopping the offline session of {AccountLoginName}.", this._player.AccountLoginName);
        }
    }

    private void OnPlayerDied(DeathInformation e)
    {
        this._player.Logger.LogDebug("Offline player '{Name}' died. Killer: {KillerName}.", this._player.Name, e.KillerName);
        this._isDead = true;
        var killedByPlayer = !string.IsNullOrEmpty(e.KillerName)
            && this._player.CurrentMap?.GetPlayers().Any(p => string.Equals(p.Name, e.KillerName, StringComparison.Ordinal)) == true;
        if (this._player.CurrentMap is { } map && this._player.CurrentMiniGame is null && !killedByPlayer)
        {
            this._savedDeathSpot = (map.Definition, this._player.Position.X, this._player.Position.Y);
        }
        else
        {
            this._savedDeathSpot = null;
        }

        this._afkSummaryTracker?.RecordDeath();

        // Do not cancel the loop here: a bot needs to keep ticking so it can resume after respawning.
        // For a normal offline session the tick stops the session on respawn, which disposes (and cancels) this helper.
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        // Randomize the loop phase, so hundreds of concurrently started players don't all tick on the
        // same 500ms boundary - smoother server load and less robotic synchrony between them.
        await Task.Delay(Rand.NextInt(0, 500), cancellationToken).ConfigureAwait(false);

        while (await this._timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await this.SafeTickAsync(cancellationToken).ConfigureAwait(false);
            if (this._player.GameContext is BotTestWorld)
            {
                // The map decides about the speed of a test run, and it can be another one now.
                this._timer.Period = BotTestClock.Shorten(TickInterval, BotTestWorld.GetSpeed(this._player));
            }
        }
    }

    private async Task SafeTickAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Run the whole tick under the player's persistence lock so its structural mutations
            // (loot pickup, combat ammo/pet destruction, queued equip/jewel actions) never overlap
            // this bot's periodic progress save, which runs on a separate timer. The tick has no
            // internal delays, so the lock is held only for its brief duration.
            var tickStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                await this._player.RunPersistenceExclusiveAsync(() => this.TickAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                var elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - tickStart;
                if (this._player.Account?.IsBot == true)
                {
                    HNMO.Interfaces.SeasonCostMeter.RecordBotTicks(elapsed);
                }
                else
                {
                    HNMO.Interfaces.SeasonCostMeter.RecordPlayerTicks(elapsed);
                }
            }
            this._player.OnAiTickSucceeded();
        }
        catch (OperationCanceledException)
        {
            // expected during shutdown
        }
        catch (Exception ex)
        {
            this._player.Logger.LogError(ex, "Error in offline player helper tick for {AccountLoginName}.", this._player.AccountLoginName);
            this._player.OnAiTickFailed();
        }
    }

    private async ValueTask TickAsync(CancellationToken cancellationToken)
    {
        if (this._player is BotPlayer { IsPaused: true })
        {
            return;
        }

        // Actions queued from outside the tick (e.g. skill learning on level-up) run here, serialized
        // with the combat handler - so nothing mutates the skill list while combat is enumerating it.
        await this._player.DrainPendingBotActionsAsync().ConfigureAwait(false);

        if (Volatile.Read(ref this._stopRequested) != 0)
        {
            // The session ends in a moment, it doesn't play or pay anymore.
            return;
        }

        if (await this.HandleDeathAsync().ConfigureAwait(false))
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (!this._player.RespawnAndContinue
            && !this._player.IsOffTrade
            && !HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:offlevel"))
        {
            this.TriggerStopOfSession(LiveStopReason.Unavailable);
            return;
        }

        if (!this._player.IsOffTrade && this._player.Account?.IsBot != true)
        {
            if (this._sessionStartedUtc == default)
            {
                this._sessionStartedUtc = this.Clock.GetUtcNow();
            }

            if (this._player.SelectedCharacter is { Id: var charId } && charId != Guid.Empty)
            {
                var offPrefs = MuHelper.HumanLoopAutoPlayService.GetCharacterPreferences(charId);
                if (offPrefs.AutoStopMinutes > 0 && this.Clock.GetUtcNow() >= this._sessionStartedUtc.AddMinutes(offPrefs.AutoStopMinutes))
                {
                    this.TriggerStopOfSession(LiveStopReason.TimeUp);
                    return;
                }

                if (offPrefs.RetreatBelowHpPercent > 0
                    && this._player.CurrentMiniGame is null
                    && !this._player.IsAtSafezone()
                    && this._player.Attributes is { } hpAttrs
                    && hpAttrs[Stats.MaximumHealth] > 0
                    && (hpAttrs[Stats.CurrentHealth] / hpAttrs[Stats.MaximumHealth]) * 100.0 < offPrefs.RetreatBelowHpPercent
                    && !HasHealingPotion(this._player))
                {
                    await this._player.WarpToSafezoneAsync().ConfigureAwait(false);
                    this.TriggerStopOfSession(LiveStopReason.Unavailable);
                    return;
                }

                if (offPrefs.UseSdPotion)
                {
                    await this.TryUseSdPotionAsync().ConfigureAwait(false);
                }
            }

            var helperConfig = this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelper.MuHelperFeaturePlugIn>()?.Configuration
                               ?? new MuHelper.MuHelperConfiguration();
            if (this._player.CurrentMap?.Definition is { } mapDef && !helperConfig.IsMapAllowed(mapDef.Number))
            {
                MuHelper.MuHelperDailyUsageTracker.FlushUsage(
                    this._player,
                    this._player.GameContext.ServerTimeZone,
                    helperConfig.DailyHoursLimit,
                    ref this._lastUsageUtc,
                    this.Clock.GetUtcNow().UtcDateTime);
                this.TriggerStopOfSession(LiveStopReason.Unavailable);
                return;
            }

            if (MuHelper.MuHelperDailyUsageTracker.RecordAndCheckExceeded(
                this._player,
                this._player.GameContext.ServerTimeZone,
                helperConfig.DailyHoursLimit,
                ref this._lastUsageUtc,
                this.Clock.GetUtcNow().UtcDateTime))
            {
                MuHelper.MuHelperDailyUsageTracker.FlushUsage(
                    this._player,
                    this._player.GameContext.ServerTimeZone,
                    helperConfig.DailyHoursLimit,
                    ref this._lastUsageUtc,
                    this.Clock.GetUtcNow().UtcDateTime);
                this.TriggerStopOfSession(LiveStopReason.Unavailable);
                return;
            }
        }

        if (this._player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return;
        }

        if (!await this._zenHandler.DeductZenAsync().ConfigureAwait(false))
        {
            this.TriggerStopOfSession(LiveStopReason.NoZen);
            return;
        }

        await this._repairHandler.PerformRepairsAsync().ConfigureAwait(false);
        await this._petHandler.CheckPetDurabilityAsync().ConfigureAwait(false);
        await this.TrySellSafeJunkInTownAsync().ConfigureAwait(false);
        await this.RunHumanLoopHooksAsync().ConfigureAwait(false);

        if (this.IsOnSkillCooldown())
        {
            return;
        }

        // CMuHelper::Work() order: Buff → RecoverHealth → ObtainItem → Regroup → Attack.
        if (!await this._buffHandler.PerformBuffsAsync().ConfigureAwait(false))
        {
            return;
        }

        await this._healingHandler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        if (this._player.Caution.IsRetreating)
        {
            // A nearly dead bot steps back (the navigator moves it) and only heals itself.
            return;
        }

        if (this._player is { Account.IsBot: true, ShopStorage.StoreOpen: true })
        {
            // It stands at its store until the navigator closes it.
            return;
        }

        await this._combatHandler.PerformDrainLifeRecoveryAsync().ConfigureAwait(false);
        if (!IsLowHealthForLooting(this._player))
        {
            await this._itemPickupHandler.PickupItemsAsync().ConfigureAwait(false);
        }

        if (this._player.IsWalking)
        {
            return;
        }

        if (!await this._movementHandler.RegroupAsync().ConfigureAwait(false))
        {
            return;
        }

        await this._combatHandler.PerformAttackAsync().ConfigureAwait(false);
    }

    internal async ValueTask TrySellSafeJunkInTownAsync()
    {
        if (this._player is BotPlayer
            || !this._player.AutoSellSafeJunk
            || this._player.BackupInventory is not null
            || this._player.Inventory is not { } inventory
            || !this._player.IsAtSafezone())
        {
            return;
        }

        if (++this._sellCheckTicks < 20)
        {
            return;
        }

        this._sellCheckTicks = 0;
        await this._player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!this._player.AutoSellSafeJunk
                || this._player.BackupInventory is not null
                || this._player.Inventory is not { } currentInventory
                || !this._player.IsAtSafezone())
            {
                return;
            }

            var extensions = this._player.SelectedCharacter?.InventoryExtensions ?? 0;
            var junkItems = currentInventory.Items
                .Where(item => IsSafeOfflineJunk(item, extensions))
                .ToList();
            if (junkItems.Count == 0)
            {
                return;
            }

            var calculator = new ItemPriceCalculator();
            var soldAny = false;
            foreach (var item in junkItems)
            {
                if (ItemCosts.IsLocked(this._player, item))
                {
                    continue;
                }

                var slot = item.ItemSlot;
                var price = (int)Math.Clamp(calculator.CalculateSellingPrice(item), 0, int.MaxValue);
                if (price > 0 && !this._player.TryAddMoney(price))
                {
                    // Player is already at max Zen: keep the item in the bag so nothing is destroyed unpaid.
                    continue;
                }

                await currentInventory.RemoveItemAsync(item).ConfigureAwait(false);
                if (price > 0)
                {
                    this._player.LiveSessionTracker.RecordZenGained(price);
                }

                await this._player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
                await this._player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
                await this._player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                soldAny = true;
            }

            if (soldAny)
            {
                await this._player.SaveProgressAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    internal static bool IsSafeOfflineJunk(Item item, int inventoryExtensions = 0)
    {
        var bagEndExclusive = Math.Min(
            InventoryConstants.GetInventorySize(inventoryExtensions),
            InventoryConstants.FirstStoreItemSlotIndex);
        if (item.ItemSlot < InventoryConstants.EquippableSlotsCount
            || item.ItemSlot >= bagEndExclusive
            || item.ItemSlot >= InventoryConstants.FirstStoreItemSlotIndex
            || item.ItemSlot == InventoryConstants.PentagramSlot
            || item.Definition is not { Group: <= 11 }
            || item.Level > 6
            || item.HasSkill
            || item.SocketCount > 0
            || item.ItemOptions.Count > 0
            || item.ItemSetGroups.Count > 0)
        {
            return false;
        }

        return true;
    }

    private async ValueTask<bool> HandleDeathAsync()
    {
        if (this._isDead)
        {
            if (!this._player.IsAlive)
            {
                // Player hasn't respawned yet, skip the tick and check again on the next interval.
                return true;
            }

            if (this._player.RespawnAndContinue)
            {
                // Bots keep playing: reset the death state and re-anchor the hunting origin to the respawn
                // position so the navigator picks a fresh hunting ground from where the bot came back to life.
                // A death by a player's hand may have left a pending revenge - arm it now (the navigator
                // then marches the bot back to its death site instead of picking a hunting ground).
                this._isDead = false;
                this._player.HuntingOrigin = this._player.Position;
                this._player.HuntingSpot = null;
                this._player.ArmRevengeAfterRespawn();
                this._player.Logger.LogInformation("Bot '{Name}' respawned; resuming.", this._player.Name);
                return false;
            }

            if (this._player.SelectedCharacter is { Id: var charId }
                && charId != Guid.Empty
                && this._player.CurrentMiniGame is null
                && MuHelper.HumanLoopAutoPlayService.GetCharacterPreferences(charId).ReturnAfterDeath
                && this._savedDeathSpot is { } returnSpot
                && this._returnAfterDeathCount < MaxReturnAfterDeathCount)
            {
                this._isDead = false;
                this._savedDeathSpot = null;
                this._returnAfterDeathCount++;
                var gate = new HNMO.DataModel.Configuration.ExitGate
                {
                    Map = returnSpot.Map,
                    X1 = returnSpot.X,
                    X2 = returnSpot.X,
                    Y1 = returnSpot.Y,
                    Y2 = returnSpot.Y,
                };
                await this._player.WarpToAsync(gate).ConfigureAwait(false);
                return false;
            }

            if (this._returnAfterDeathCount >= MaxReturnAfterDeathCount)
            {
                this._player.Logger.LogInformation("Offline player '{Name}' reached max return-after-death limit ({Limit}); stopping session.", this._player.Name, MaxReturnAfterDeathCount);
            }

            if (this._player.Account?.LoginName is { } loginName)
            {
                this._player.Logger.LogInformation("Offline player died and successfully respawned. Stopping session for {0}.", loginName);
                this.TriggerStopOfSession(LiveStopReason.Died);
            }

            return true;
        }

        return false;
    }

    private bool IsOnSkillCooldown()
    {
        if (this._combatHandler.SkillCooldownTicks > 0)
        {
            this._combatHandler.DecrementCooldown();
            return true;
        }

        return false;
    }

    private async ValueTask RunHumanLoopHooksAsync()
    {
        if (++this._humanLoopCheckTicks < 20)
        {
            return;
        }

        this._humanLoopCheckTicks = 0;
        if (this._player is BotPlayer || this._player.CurrentMap is null)
        {
            return;
        }

        // Return to the saved hunting spot after an auto-joined event finishes.
        if (this._player.CurrentMiniGame is null && this._preEventHuntingSpot is { } spot)
        {
            this._preEventHuntingSpot = null;
            var returnGate = new HNMO.DataModel.Configuration.ExitGate
            {
                Map = spot.Map,
                X1 = spot.X,
                X2 = spot.X,
                Y1 = spot.Y,
                Y2 = spot.Y,
            };
            await this._player.WarpToAsync(returnGate).ConfigureAwait(false);
            return;
        }

        if (this._player.CurrentMiniGame is null)
        {
            var isClassic = HNMO.GameLogic.PlugIns.ClassicRules.Active;
            var candidates = isClassic ? new[] { "BC", "DS" } : new[] { "BC", "DS", "CC" };
            var savedMap = this._player.CurrentMap.Definition;
            var savedPos = this._player.Position;
            var joined = await MuHelper.HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(
                this._player,
                candidates,
                hasValidTicket: MuHelper.HumanLoopAutoPlayService.HasEventTicketInBag,
                tryEnterEvent: MuHelper.HumanLoopAutoPlayService.TryEnterScheduledMiniGameAsync,
                isClassicSeason: isClassic).ConfigureAwait(false);
            if (joined is not null)
            {
                this._preEventHuntingSpot = (savedMap, savedPos.X, savedPos.Y);
                return;
            }
        }

        await MuHelper.HumanLoopAutoPlayService.TryProgressLiveMapFromWarpListAsync(this._player).ConfigureAwait(false);

        if (this._player.CurrentMiniGame is null && this._player.CurrentMap is not null)
        {
            var charPrefs = this._player.SelectedCharacter is { Id: var pid } && pid != Guid.Empty
                ? MuHelper.HumanLoopAutoPlayService.GetCharacterPreferences(pid)
                : MuHelper.CharacterHumanLoopPreferences.DefaultOff;

            if (charPrefs.JewelsToVault && this._player.IsAtSafezone() && this._player.Inventory is { } inv)
            {
                var nowUtc = this._timeProvider.GetUtcNow();
                var jewelCount = CountEligibleJewels(this._player, inv);
                var waitingAfterFull = this._vaultFullAtUtc is { } fullAt
                    && (nowUtc - fullAt) < VaultFullRetryInterval
                    && jewelCount == this._vaultFullJewelCount;
                if (jewelCount > 0 && !waitingAfterFull)
                {
                    var deposit = await TryDepositJewelsViaVaultSessionAsync(this._player, inv).ConfigureAwait(false);
                    if (deposit.Outcome == JewelDepositOutcome.VaultLocked && !this._reportedLockedVaultForJewels)
                    {
                        this._reportedLockedVaultForJewels = true;
                        this._afkSummaryTracker?.RecordNote("vault_locked_jewels_kept");
                    }
                    else if (deposit.Outcome == JewelDepositOutcome.VaultFull)
                    {
                        this._vaultFullAtUtc = nowUtc;
                        this._vaultFullJewelCount = deposit.RemainingCount;
                    }
                    else if (deposit.Outcome == JewelDepositOutcome.Moved)
                    {
                        this._vaultFullAtUtc = null;
                        this._vaultFullJewelCount = 0;
                    }
                }
            }

            // Only skip the town trip if the player explicitly switched it OFF (null = preserve existing host behavior).
            if (charPrefs.TownTripForPotionsAndRepair != false)
            {
                var savedMap = this._player.CurrentMap.Definition;
                var savedPos = this._player.Position;
                var effectiveSettings = MuHelper.MuHelperFeaturePolicy.WrapForPlayer(this._player.MuHelperSettings, this._player);
                var restockResult = await new MuHelper.HumanLoopAutoPlayService().TryRestockAndSellAsync(
                    this._player,
                    alreadyHoldingPersistenceLock: true,
                    buyHp: effectiveSettings?.UseHealPotion ?? true,
                    buyMp: effectiveSettings?.UseManaPotion is true).ConfigureAwait(false);
                if (restockResult.Triggered && this._player.IsAlive && this._player.CurrentMap?.Definition != savedMap)
                {
                    var returnGate = new HNMO.DataModel.Configuration.ExitGate
                    {
                        Map = savedMap,
                        X1 = savedPos.X,
                        X2 = savedPos.X,
                        Y1 = savedPos.Y,
                        Y2 = savedPos.Y,
                    };
                    await this._player.WarpToAsync(returnGate).ConfigureAwait(false);
                }
            }
        }
    }

    internal static bool HasHealingPotion(Player player)
        => player.Inventory?.Items.Any(i =>
            i.Durability > 0
            && i.Definition is { } def
            && HealingHandler.HealthPotionPriority.Any(p => p.Group == def.Group && p.Number == def.Number)) == true;

    internal static bool IsJewelForVault(Item item)
    {
        if (item.Definition is not { } def)
        {
            return false;
        }

        return (def.Group == 12 && def.Number == 15)
            || (def.Group == 14 && def.Number is 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44);
    }

    internal enum JewelDepositOutcome
    {
        None,
        Moved,
        VaultLocked,
        VaultFull,
        NoVaultKeeper,
        Busy,
        SaveFailed,
    }

    internal readonly record struct JewelDepositResult(JewelDepositOutcome Outcome, int MovedCount, int RemainingCount);

    internal static int CountEligibleJewels(Player player, IInventoryStorage inventory)
        => inventory.Items.Count(i => i.ItemSlot >= InventoryConstants.FirstEquippableItemSlotIndex + 12 && IsJewelForVault(i) && !ItemCosts.IsLocked(player, i));

    internal static async ValueTask<JewelDepositResult> TryDepositJewelsViaVaultSessionAsync(
        Player player,
        IInventoryStorage inventory,
        NonPlayerCharacter? vaultKeeper = null,
        Func<Task<bool>>? saveAsync = null)
    {
        var jewels = inventory.Items
            .Where(i => i.ItemSlot >= InventoryConstants.FirstEquippableItemSlotIndex + 12 && IsJewelForVault(i) && !ItemCosts.IsLocked(player, i))
            .ToList();
        if (jewels.Count == 0)
        {
            return new JewelDepositResult(JewelDepositOutcome.None, 0, 0);
        }

        if (player.Account is null
            || player.BackupInventory is not null
            || player.OpenedNpc is not null
            || player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return new JewelDepositResult(JewelDepositOutcome.Busy, 0, jewels.Count);
        }

        // Never bypass the vault lock, PIN requirement, or Arena rules.
        if (player.IsVaultLocked || !string.IsNullOrWhiteSpace(player.Account.VaultPassword))
        {
            return new JewelDepositResult(JewelDepositOutcome.VaultLocked, 0, jewels.Count);
        }

        if (await PlugIns.Arena.ArenaRules.RefuseAsync(player, PlugIns.Arena.ArenaRules.Action.Vault).ConfigureAwait(false))
        {
            return new JewelDepositResult(JewelDepositOutcome.Busy, 0, jewels.Count);
        }

        vaultKeeper ??= player.CurrentMap?
            .GetNpcsInRange(player.Position, 20)
            .FirstOrDefault(n => n.Definition.NpcWindow == NpcWindow.VaultStorage);
        if (vaultKeeper is null)
        {
            return new JewelDepositResult(JewelDepositOutcome.NoVaultKeeper, 0, jewels.Count);
        }

        var movedCount = 0;
        var vaultFull = false;
        try
        {
            // Open the real vault session exactly as a player does at the keeper (no hand-built Storage).
            await new TalkNpcAction().TalkToNpcAsync(player, vaultKeeper).ConfigureAwait(false);
            if (player.OpenedNpc?.Definition.NpcWindow != NpcWindow.VaultStorage || player.Vault is not { } vaultStorage)
            {
                return new JewelDepositResult(JewelDepositOutcome.Busy, 0, jewels.Count);
            }

            if (player.IsVaultLocked)
            {
                return new JewelDepositResult(JewelDepositOutcome.VaultLocked, 0, jewels.Count);
            }

            var moveAction = new MoveItemAction();
            foreach (var item in jewels)
            {
                if (vaultStorage.CheckInvSpace(item) is not { } targetSlot)
                {
                    vaultFull = true;
                    break;
                }

                var sourceSlot = item.ItemSlot;
                // Use the same atomic move path as a manual drag-and-drop; stop at the first refusal.
                await moveAction.MoveItemAsync(player, sourceSlot, Storages.Inventory, targetSlot, Storages.Vault).ConfigureAwait(false);
                if (vaultStorage.GetItem(targetSlot) == item && inventory.GetItem(sourceSlot) != item)
                {
                    movedCount++;
                }
                else
                {
                    vaultFull = true;
                    break;
                }
            }

            if (movedCount > 0)
            {
                var save = saveAsync ?? (() => player.SaveProgressAsync().AsTask());
                var saved = await save().ConfigureAwait(false);
                if (!saved)
                {
                    player.Logger.LogWarning("Offline jewel deposit to vault was not saved for {CharacterName}.", player.Name);
                    return new JewelDepositResult(JewelDepositOutcome.SaveFailed, movedCount, jewels.Count - movedCount);
                }
            }

            var remaining = jewels.Count - movedCount;
            if (vaultFull)
            {
                return new JewelDepositResult(JewelDepositOutcome.VaultFull, movedCount, remaining);
            }

            return new JewelDepositResult(movedCount > 0 ? JewelDepositOutcome.Moved : JewelDepositOutcome.None, movedCount, remaining);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Offline jewel deposit to vault failed for {CharacterName}.", player.Name);
            return new JewelDepositResult(JewelDepositOutcome.SaveFailed, movedCount, jewels.Count - movedCount);
        }
        finally
        {
            if (player.OpenedNpc is not null)
            {
                await new HNMO.GameLogic.PlayerActions.CloseNpcDialogAction()
                    .CloseNpcDialogAsync(player, saveAfterCrafting: false)
                    .ConfigureAwait(false);
            }
        }
    }

    private async ValueTask TryUseSdPotionAsync()
    {
        if (this._player.Attributes is not { } attrs || attrs[Stats.MaximumShield] <= 0)
        {
            return;
        }

        if ((attrs[Stats.CurrentShield] / attrs[Stats.MaximumShield]) >= 0.5)
        {
            return;
        }

        var sdPotion = this._player.Inventory?.Items.FirstOrDefault(i =>
            i.Durability > 0
            && i.Definition is { Group: 14 } def
            && def.Number is 35 or 36 or 37);
        if (sdPotion is null)
        {
            return;
        }

        // Route through the game's own consume action (cooldown, exact restore percentage, and messages).
        await new HNMO.GameLogic.PlayerActions.ItemConsumeActions.ItemConsumeAction()
            .HandleConsumeRequestAsync(this._player, sdPotion.ItemSlot, 0, HNMO.GameLogic.PlayerActions.ItemConsumeActions.FruitUsage.Undefined)
            .ConfigureAwait(false);
    }

    internal static bool IsLowHealthForLooting(Player player)
    {
        if (player.Attributes is not { } attrs)
        {
            return false;
        }

        var maxHp = attrs[Stats.MaximumHealth];
        return maxHp > 0 && (attrs[Stats.CurrentHealth] / maxHp) < 0.35;
    }
}
