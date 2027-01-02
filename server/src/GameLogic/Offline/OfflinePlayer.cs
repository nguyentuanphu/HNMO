// <copyright file="OfflinePlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;
using HNMO.PlugIns;

/// <summary>
/// An offline player that continues leveling after the real client disconnects.
/// </summary>
public class OfflinePlayer : Player
{
    /// <summary>
    /// A player who killed this bot this many times gets no (further) revenge: walking back a third
    /// time into the same lost fight would just be a death loop feeding the killer free kills.
    /// </summary>
    private const int RepeatedKillThreshold = 2;

    /// <summary>
    /// How long an attack by a player stays "hot" as a self-defense target, counted from the LAST hit
    /// (every attack refreshes it). Long enough to hold a grudge: an attacker who breaks off and comes
    /// back within this window stays the bot's priority target instead of being forgiven after
    /// seconds - whether it may actually be struck is decided per attack by <see cref="Bots.BotPvpRules"/>.
    /// </summary>
    private static readonly TimeSpan AggressionMemory = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a revenge stays armed after the respawn. One attempt only: if the bot has not reached
    /// its death site within this time (long routes, fights on the way), it gives up and hunts normally.
    /// </summary>
    private static readonly TimeSpan RevengeDuration = TimeSpan.FromMinutes(3);

    /// <summary>
    /// How long the bot keeps away from hunting grounds near its death site after the same player
    /// killed it repeatedly (see <see cref="RepeatedKillThreshold"/>).
    /// </summary>
    private static readonly TimeSpan DeathSiteAvoidanceDuration = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a death counts toward <see cref="RepeatedKillThreshold"/>. A kill by a player the bot
    /// has not seen for this long counts as a fresh grudge again, not as a repeated one.
    /// </summary>
    private static readonly TimeSpan DeathCountMemory = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How often each (human) player killed this bot recently, keyed by character name. Written by the
    /// death plugin and read by the AI ticks, hence concurrent.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DeathRecord> _deathsByKiller = new();

    private OfflinePlayerMuHelper? _intelligence;
    private Task? _intelligenceDisposeTask;
    private CancellationTokenSource? _offTradeMonitorCts;
    private Task? _offTradeMonitorTask;
    private int _offTradePendingSave;
    private volatile bool _pickupEnabled = true;
    private readonly SemaphoreSlim _controlGate = new(1, 1);

    /// <summary>Gets or sets a value indicating whether offline safe-junk selling in town is enabled (default <see langword="false"/>).</summary>
    public bool AutoSellSafeJunk { get; set; }

    /// <summary>
    /// The player who most recently attacked this bot, with the time of that attack. Written from the
    /// attack path and read from the AI tick; immutable and written atomically (a single reference
    /// store), so the two can access it without a lock and without a torn <see cref="DateTime"/> read.
    /// </summary>
    private volatile Aggression? _aggression;

    /// <summary>
    /// The pending (not yet armed, <see cref="RevengeState.ExpiresAtUtc"/> is null) or armed revenge.
    /// The state object is immutable and the field is written atomically, so the death plugin and the
    /// AI ticks can access it without a lock.
    /// </summary>
    private volatile RevengeState? _revenge;

    /// <summary>See <see cref="TryGetDeathSiteToAvoid"/>; immutable and written atomically, like <see cref="_revenge"/>.</summary>
    private volatile DeathSite? _deathSiteToAvoid;

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflinePlayer"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    public OfflinePlayer(IGameContext gameContext)
        : base(gameContext)
    {
        this.Caution = new Bots.BotCaution((gameContext as Bots.TestRuns.BotTestWorld)?.Clock);
    }

    /// <summary>
    /// Gets the login name this offline player belongs to.
    /// </summary>
    public string? AccountLoginName => this.Account?.LoginName;

    /// <summary>
    /// Gets the start timestamp of the offline session.
    /// </summary>
    public DateTime StartTimestamp { get; internal set; }

    /// <summary>
    /// Gets a value indicating whether this offline session is an off-trade shop (standing in town without combat AI).
    /// </summary>
    public bool IsOffTrade { get; private set; }

    /// <summary>
    /// Gets a value indicating whether an off-trade session automatically stops once its store is empty.
    /// </summary>
    public bool OffTradeStopWhenSoldOut { get; private set; } = true;

    /// <summary>
    /// Gets the UTC timestamp after which an off-trade session expires, or <c>null</c> if unlimited.
    /// </summary>
    public DateTime? OffTradeExpiresAtUtc { get; private set; }

    /// <summary>
    /// Gets or sets the position the intelligence hunts around. For a plain offline player this is
    /// the spawn position and never changes. Bots update it to roam between hunting grounds.
    /// </summary>
    public Point HuntingOrigin { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether item pickup is enabled for this offline session only.
    /// Never persisted to <see cref="Character.MuHelperConfiguration"/>.
    /// </summary>
    public bool PickupEnabled
    {
        get => this._pickupEnabled;
        set => this._pickupEnabled = value;
    }

    /// <summary>
    /// Gets a value indicating whether the player should keep playing after dying and respawning.
    /// A normal offline session ends on death; bots override this to keep running forever.
    /// </summary>
    public virtual bool RespawnAndContinue => false;

    /// <summary>
    /// Gets actions queued from outside the AI tick (e.g. skill learning on level-up), which the
    /// <see cref="OfflinePlayerMuHelper"/> drains at the start of each tick. This serializes such
    /// mutations with the combat handler, so e.g. the skill list is never modified while combat is
    /// enumerating it.
    /// </summary>
    internal System.Collections.Concurrent.ConcurrentQueue<Func<ValueTask>> PendingBotActions { get; } = new();

    /// <summary>
    /// Gets the player who most recently attacked this bot (self-defense target), if the aggression
    /// is recent enough and the aggressor is still a viable target.
    /// </summary>
    internal Player? RecentAggressor
    {
        get
        {
            if (this._aggression is { } aggression
                && DateTime.UtcNow - aggression.AtUtc <= AggressionMemory
                && aggression.Aggressor.IsAlive
                && !aggression.Aggressor.IsAtSafezone())
            {
                return aggression.Aggressor;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets or sets the pending party invitation from a player, scheduled by
    /// <see cref="Bots.BotPartyHandler"/> and executed with a human-like delay in the bot's tick.
    /// </summary>
    internal Bots.PendingPartyInvite? PendingPartyInvite { get; set; }

    /// <summary>
    /// Gets or sets the hunting ground or target this bot has claimed, or <c>null</c> if it has none.
    /// Maintained by <see cref="Bots.BotNavigator"/>; independent bots use it to avoid farming each
    /// other's spot. The claim survives short errands such as shopping, so the bot can return to it.
    /// </summary>
    internal Bots.HuntingSpot? HuntingSpot { get; set; }

    /// <summary>
    /// Gets what this bot learned from danger.
    /// </summary>
    internal Bots.BotCaution Caution { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is currently on a shopping trip (walking to
    /// or trading with a merchant), maintained by <see cref="Bots.BotNavigator"/>. While on an errand
    /// the bot declines party invitations, like a busy player would.
    /// </summary>
    internal bool IsOnShoppingTrip { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is currently walking to a buff NPC to claim the
    /// free buff it offers (e.g. the Elf Soldier), maintained by <see cref="Bots.BotNavigator"/>.
    /// While on an errand the bot declines party invitations, like a busy player would.
    /// </summary>
    internal bool IsOnBuffTrip { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot is currently on its way to the chaos machine to
    /// upgrade a piece of its gear, maintained by <see cref="Bots.BotNavigator"/>. Like the other
    /// errands, it makes the bot decline party invitations meanwhile.
    /// </summary>
    internal bool IsOnChaosMachineTrip { get; set; }

    /// <summary>
    /// Gets a value indicating whether a revenge against a player killer is pending or armed - the
    /// bot has unfinished business and is in no mood to group up.
    /// </summary>
    internal bool HasRevengeIntent => this._revenge is not null;

    /// <summary>
    /// Gets or sets the time the character last struck something. It is the only honest answer to
    /// "is this map paying off": whatever keeps a bot from fighting - monsters it may not engage,
    /// grounds another bot empties first, a map its level opened but its body cannot handle - the
    /// symptom is the same, and so is the remedy (see <see cref="Bots.BotNavigator"/>: move to easier
    /// ground rather than walk between hunting grounds forever).
    /// </summary>
    internal DateTime LastAttackUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Gets or sets a predicate wired by <see cref="CombatHandler"/> reporting whether the given
    /// target id is currently excluded (e.g. unreachable or un-hittable) at the supplied UTC time.
    /// </summary>
    internal Func<ushort, DateTime, bool>? IsTargetExcluded { get; set; }

    /// <summary>
    /// Initializes the offline player by loading the account fresh from the database.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="characterName">The character name to continue with.</param>
    /// <returns><c>true</c> if successfully started.</returns>
    public ValueTask<bool> InitializeAsync(string loginName, string characterName)
        => this.InitializeCoreAsync(loginName, characterName, isOffTrade: false, maxDurationHours: 0, stopWhenSoldOut: true);

    /// <summary>
    /// Initializes an offline trade (<c>/offtrade</c>) session that keeps the personal store open without auto-play helper combat AI.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="characterName">The character name to continue with.</param>
    /// <param name="maxDurationHours">Maximum duration in hours before automatic sign-off (<c>0</c> = unlimited).</param>
    /// <param name="stopWhenSoldOut">Whether to automatically stop when the last store item sells.</param>
    /// <returns><c>true</c> if successfully started.</returns>
    public ValueTask<bool> InitializeOffTradeAsync(string loginName, string characterName, int maxDurationHours, bool stopWhenSoldOut)
        => this.InitializeCoreAsync(loginName, characterName, isOffTrade: true, maxDurationHours, stopWhenSoldOut);

    /// <summary>
    /// Stops the offline player and removes it from the world.
    /// </summary>
    public virtual async ValueTask StopAsync()
    {
        await this.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Marks this off-trade session as having pending proceeds (Zen or coins) that should be flushed on the next monitor tick.
    /// </summary>
    internal void MarkOffTradePendingSave()
    {
        Interlocked.Exchange(ref this._offTradePendingSave, 1);
    }

    /// <summary>
    /// Registers a player who attacked this bot, so the combat AI can defend itself.
    /// </summary>
    /// <param name="aggressor">The player who attacked this bot.</param>
    internal void RegisterAggressor(Player aggressor)
    {
        this._aggression = new Aggression(aggressor, DateTime.UtcNow);
    }

    /// <summary>
    /// Registers that a (human) player killed this bot. The first kill makes a revenge pending: after
    /// respawning on the same map, the bot marches back to the place of its death (driven by the
    /// <see cref="Bots.BotNavigator"/>) with re-armed aggressor memory, so it attacks the killer on
    /// sight. A repeated kill by the same player (see <see cref="RepeatedKillThreshold"/>) cancels
    /// revenge instead and makes the bot avoid hunting grounds near the death site for a while.
    /// </summary>
    /// <param name="killer">The player who killed this bot.</param>
    internal void RegisterDeathByPlayer(Player killer)
    {
        if (this.CurrentMap?.Definition is not { } deathMap)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var deathPosition = this.Position;
        var record = this._deathsByKiller.AddOrUpdate(
            killer.Name,
            _ => new DeathRecord(1, now),
            (_, existing) => now - existing.LastDeathUtc > DeathCountMemory
                ? new DeathRecord(1, now)
                : new DeathRecord(existing.Count + 1, now));

        var threshold = RepeatedKillThreshold;
        if (Bots.BotNature.Of(this) is { } nature)
        {
            threshold += nature.Leaning switch
            {
                Bots.BotNature.Leanings.Fighting => 1,
                Bots.BotNature.Leanings.Training => -1,
                _ => 0,
            };
        }

        if (record.Count >= threshold)
        {
            this._revenge = null;
            this._deathSiteToAvoid = new DeathSite(deathPosition, deathMap, now + DeathSiteAvoidanceDuration);
            this.Logger.LogInformation(
                "Bot '{Name}' was killed by '{Killer}' again; giving up on revenge and avoiding the area around {Position} for a while.",
                this.Name,
                killer.Name,
                deathPosition);
            return;
        }

        this._revenge = new RevengeState(killer, deathPosition, deathMap, null);
    }

    /// <summary>
    /// Arms a pending revenge once the bot respawned, called by the <see cref="OfflinePlayerMuHelper"/>
    /// when a bot resumes after death. Only a respawn on the map the bot died on qualifies (from any
    /// other map the march back would be meaningless); the aggressor memory is re-armed, so the combat
    /// AI keeps the killer prioritized (struck only when legal, see <see cref="Bots.BotPvpRules"/>),
    /// and the revenge gets its time-to-live.
    /// </summary>
    internal void ArmRevengeAfterRespawn()
    {
        if (this._revenge is not { ExpiresAtUtc: null } revenge)
        {
            return;
        }

        if (!object.Equals(this.CurrentMap?.Definition, revenge.DeathMap))
        {
            this._revenge = null;
            return;
        }

        this._revenge = revenge with { ExpiresAtUtc = DateTime.UtcNow + RevengeDuration };
        this.RegisterAggressor(revenge.Killer);
        this.Logger.LogInformation("Bot '{Name}' returns to avenge its death against '{Killer}'.", this.Name, revenge.Killer.Name);
    }

    /// <summary>
    /// Gets the destination of an armed, still running revenge. Expires the revenge when its
    /// time-to-live ran out or the bot is no longer on the map it died on (e.g. it warped away).
    /// </summary>
    /// <param name="currentMap">The map the bot is currently on.</param>
    /// <param name="deathSite">The place of the bot's death to march back to.</param>
    /// <returns><c>true</c> if a revenge is active and <paramref name="deathSite"/> was set.</returns>
    internal bool TryGetRevengeDestination(GameMapDefinition currentMap, out Point deathSite)
    {
        deathSite = default;
        if (this._revenge is not { ExpiresAtUtc: { } expiresAt } revenge)
        {
            return false;
        }

        if (DateTime.UtcNow > expiresAt)
        {
            this.ExpireRevenge("it timed out before the bot reached the death site");
            return false;
        }

        if (!object.Equals(currentMap, revenge.DeathMap))
        {
            this.ExpireRevenge("the bot left the map it died on");
            return false;
        }

        deathSite = revenge.DeathPosition;
        return true;
    }

    /// <summary>
    /// Ends an active revenge - the single attempt is spent, the bot returns to its normal routine.
    /// The aggressor memory is deliberately left armed: if the killer is still around, the combat AI
    /// engages it, and if it strikes again, self-defense re-arms the memory anyway.
    /// </summary>
    /// <param name="reason">Why the revenge ended, for the log.</param>
    internal void ExpireRevenge(string reason)
    {
        if (this._revenge is { } revenge)
        {
            this._revenge = null;
            this.Logger.LogInformation("Bot '{Name}' revenge against '{Killer}' ended: {Reason}.", this.Name, revenge.Killer.Name, reason);
        }
    }

    /// <summary>
    /// Gets the death site the bot should keep away from when picking a hunting ground - set after the
    /// same player killed it repeatedly, so it stops walking back into the same lost fight.
    /// </summary>
    /// <param name="currentMap">The map the bot is currently on.</param>
    /// <param name="deathSite">The place of the repeated deaths.</param>
    /// <returns><c>true</c> if an avoidance is active on the given map and <paramref name="deathSite"/> was set.</returns>
    internal bool TryGetDeathSiteToAvoid(GameMapDefinition currentMap, out Point deathSite)
    {
        deathSite = default;
        if (this._deathSiteToAvoid is not { } site
            || this.Caution.UtcNow > site.AvoidUntilUtc
            || !object.Equals(currentMap, site.Map))
        {
            return false;
        }

        deathSite = site.Position;
        return true;
    }

    /// <summary>
    /// Remembers that a monster killed this bot. After a repeated death near the same place it avoids the hunting grounds
    /// there for a while (see <see cref="TryGetDeathSiteToAvoid"/>).
    /// </summary>
    internal void RegisterDeathByMonster()
    {
        if (this.CurrentMap?.Definition is not { } map)
        {
            return;
        }

        var now = this.Caution.UtcNow;
        if (this.Caution.RegisterDeath(map.Number, this.Position, now))
        {
            this._deathSiteToAvoid = new DeathSite(this.Position, map, now + DeathSiteAvoidanceDuration);
            this.Logger.LogDebug("Bot '{Name}' died near {Position} again; it avoids the place for a while.", this.Name, this.Position);
        }
    }

    /// <summary>
    /// Executes and removes all queued <see cref="PendingBotActions"/>.
    /// </summary>
    internal async ValueTask DrainPendingBotActionsAsync()
    {
        while (this.PendingBotActions.TryDequeue(out var action))
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Queued bot action failed for {Account}.", this.AccountLoginName);
            }
        }
    }

    /// <summary>
    /// Called when an AI tick of this player finished without an exception. Does nothing here - a bot
    /// uses it to forget earlier failures (see <see cref="Bots.BotPlayer"/>).
    /// </summary>
    internal virtual void OnAiTickSucceeded()
    {
        // Nothing to do for a plain offline player.
    }

    /// <summary>
    /// Called when an AI tick of this player threw. Does nothing here, so the human offline mode keeps
    /// behaving exactly as before; a bot counts the failures and asks for a restart when they don't stop
    /// (see <see cref="Bots.BotPlayer"/>).
    /// </summary>
    internal virtual void OnAiTickFailed()
    {
        // Nothing to do for a plain offline player.
    }

    /// <inheritdoc />
    protected override async ValueTask InternalDisconnectAsync()
    {
        if (this._offTradeMonitorCts is { } cts)
        {
            this._offTradeMonitorCts = null;
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        if (this._intelligence is { } intelligence)
        {
            this._intelligence = null;
            this._intelligenceDisposeTask = DetachedTask.Run(async () =>
            {
                try
                {
                    await intelligence.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this.Logger.LogError(ex, "Error disposing intelligence for offline player {AccountLoginName}.", this.AccountLoginName);
                }
            });
        }

        await base.InternalDisconnectAsync().ConfigureAwait(false);
        await this.LogOffAfterSaveAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        if (this._intelligenceDisposeTask is { } disposeTask)
        {
            await disposeTask.ConfigureAwait(false);
        }

        if (this._offTradeMonitorTask is { } monitorTask)
        {
            try
            {
                await monitorTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
        }

        await base.DisposeAsyncCore().ConfigureAwait(false);
        this._controlGate.Dispose();
    }

    /// <inheritdoc />
    protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
        => new OfflineViewPlugInContainer(this);

    /// <summary>
    /// Starts the intelligence which drives this offline player. Overridden by bots to also run navigation.
    /// </summary>
    protected virtual void StartIntelligence()
    {
        this._intelligence = new OfflinePlayerMuHelper(this);
        this._intelligence.Start();
    }

    /// <summary>
    /// Logs the account off at the login server, after the character left the game and was saved. The offline
    /// session keeps its account logged in while it runs (see OfflinePlayerManager); a disconnect which doesn't come
    /// from the manager (e.g. by a game master) doesn't dispose this player right away, so without this the account
    /// would stay logged in until then. A registration which a login took over is gone already and stays untouched.
    /// </summary>
    private async ValueTask LogOffAfterSaveAsync()
    {
        SeasonLoginTracker.Current.Release(this.ReleaseSharedSeasonClaim(), this.Logger);

        if (this.GameContext is not IGameServerContext gameServerContext
            || this.ReleaseLoginServerRegistration() is not { } loginName)
        {
            return;
        }

        try
        {
            await gameServerContext.LoginServer.LogOffAsync(loginName, gameServerContext.Id).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Couldn't log off [{Username}] at the login server after its offline session ended.", loginName);
        }
    }

    private async ValueTask<bool> InitializeCoreAsync(string loginName, string characterName, bool isOffTrade, int maxDurationHours, bool stopWhenSoldOut)
    {
        try
        {
            this.StartTimestamp = DateTime.UtcNow;
            this.IsOffTrade = isOffTrade;
            this.OffTradeStopWhenSoldOut = stopWhenSoldOut;
            this.OffTradeExpiresAtUtc = isOffTrade && maxDurationHours > 0
                ? this.StartTimestamp.AddHours(maxDurationHours)
                : null;

            var account = await this.PersistenceContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            if (account is null)
            {
                this.Logger.LogError("Failed to load account {LoginName} for offline session.", loginName);
                return false;
            }

            var character = account.Characters?.FirstOrDefault(c => c.Name == characterName);
            if (character is null)
            {
                this.Logger.LogError("Character {CharacterName} not found in account {LoginName}.", characterName, loginName);
                return false;
            }

            this.Account = account;

            await this.AdvanceToCharacterSelectionStateAsync().ConfigureAwait(false);

            await this.SetupCharacterAsync(character).ConfigureAwait(false);

            // Selecting the character usually entered the map already.
            if (this.CurrentMap is null)
            {
                await this.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }

            this.HuntingOrigin = this.Position;

            if (isOffTrade)
            {
                if (this.ShopStorage is { } shop)
                {
                    shop.StoreOpen = true;
                }

                this.StartOffTradeMonitor();
            }
            else
            {
                this.StartIntelligence();
            }

            this.Logger.LogDebug(
                "Offline player started (OffTrade={IsOffTrade}) for character {CharacterName} on map {Map} at {Position}.",
                isOffTrade,
                character.Name,
                character.CurrentMap?.Name,
                this.Position);

            return true;
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to initialize offline player for {LoginName}.", loginName);
            return false;
        }
    }

    private void StartOffTradeMonitor()
    {
        var cts = new CancellationTokenSource();
        this._offTradeMonitorCts = cts;
        var token = cts.Token;
        this._offTradeMonitorTask = DetachedTask.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (Interlocked.Exchange(ref this._offTradePendingSave, 0) != 0)
                    {
                        await this.SaveProgressAsync(token).ConfigureAwait(false);
                    }

                    if (this.OffTradeExpiresAtUtc is { } expiresAt && DateTime.UtcNow >= expiresAt
                        && this.AccountLoginName is { } login)
                    {
                        this.LiveSessionTracker.StopReason = LiveStopReason.TimeUp;
                        _ = DetachedTask.Run(() => this.GameContext.OfflinePlayerManager.StopAsync(login).AsTask());
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when disconnected or stopped.
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Off-trade monitor error for {AccountLoginName}.", this.AccountLoginName);
            }
        });
    }

    private async ValueTask AdvanceToCharacterSelectionStateAsync()
    {
        // Advance state to allow the intelligence to perform actions.
        await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.LoginScreen).ConfigureAwait(false);
        await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.Authenticated).ConfigureAwait(false);
        await this.PlayerState.TryAdvanceToAsync(GameLogic.PlayerState.CharacterSelection).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes a safe remote control command against a player target.
    /// Controls apply strictly to <see cref="OfflinePlayer"/> sessions (<c>/offlevel</c> or <c>/offtrade</c>);
    /// online real players are refused with <c>409 not_offlevel</c>.
    /// </summary>
    /// <param name="target">The player instance, or <see langword="null"/> if offline/not found.</param>
    /// <param name="request">The control request.</param>
    /// <param name="warpToSafezoneAsync">Optional safe-zone warp delegate for <c>return_to_town</c>.</param>
    /// <param name="stopOfflineAsync">Optional stop delegate for <c>stop_offlevel</c> and <c>return_to_town</c>.</param>
    /// <param name="isFeatureAllowed">Optional Layer-2 Hub feature gate predicate (defaults to <c>ultimate-autoplay:live-view</c>).</param>
    /// <param name="cancellationToken">Cancellation token for acquiring the per-player control lock.</param>
    /// <returns>The control outcome.</returns>
    public static async Task<HNMO.Interfaces.LiveControlResult> ExecuteSafeControlAsync(
        Player? target,
        HNMO.Interfaces.LiveControlRequest request,
        Func<OfflinePlayer, Task>? warpToSafezoneAsync = null,
        Func<string, Task>? stopOfflineAsync = null,
        Func<bool>? isFeatureAllowed = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!(isFeatureAllowed ?? (static () => HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view")))())
        {
            return new(false, 403, HNMO.Interfaces.LiveErrorCodes.FeatureNotLicensed, false, false, "Live view add-on is not licensed.");
        }

        if (target is null)
        {
            return new(false, 404, HNMO.Interfaces.LiveErrorCodes.CharacterNotFound, false, false, "Character not found.");
        }

        if (target is not OfflinePlayer offline)
        {
            return new(false, 409, HNMO.Interfaces.LiveErrorCodes.NotOfflevel, false, false, "Controls only apply while the character is in /offlevel or /offtrade.");
        }

        var acquired = false;
        try
        {
            acquired = await offline._controlGate.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return new(false, 404, HNMO.Interfaces.LiveErrorCodes.CharacterNotFound, false, false, "Character session has ended.");
        }

        if (!acquired)
        {
            return new(false, 409, HNMO.Interfaces.LiveErrorCodes.ControlBusy, offline.PickupEnabled, false, "Another control action is already in progress.");
        }

        try
        {
            var action = request.Action?.Trim().ToLowerInvariant() ?? string.Empty;
            switch (action)
            {
                case "toggle_pickup":
                    offline.PickupEnabled = request.PickupEnabled ?? !offline.PickupEnabled;
                    return new(true, 200, null, offline.PickupEnabled, false, offline.PickupEnabled ? "Session pickup enabled." : "Session pickup paused.");

                case "stop_offlevel":
                    if (!request.Confirm)
                    {
                        return new(false, 400, HNMO.Interfaces.LiveErrorCodes.ConfirmRequired, offline.PickupEnabled, false, "Confirmation (confirm: true) is required.");
                    }

                    if (offline.AccountLoginName is not { Length: > 0 } stopLogin)
                    {
                        return new(false, 409, HNMO.Interfaces.LiveErrorCodes.InvalidRequest, offline.PickupEnabled, false, "Offline session login is unavailable.");
                    }

                    var stopHandler = stopOfflineAsync;
                    var manager = offline.GameContext.OfflinePlayerManager;
                    if (stopHandler is null && manager is null)
                    {
                        return new(false, 503, HNMO.Interfaces.LiveErrorCodes.LiveViewDisabled, offline.PickupEnabled, false, "Offline player manager is unavailable.");
                    }

                    try
                    {
                        if (stopHandler is not null)
                        {
                            await stopHandler(stopLogin).ConfigureAwait(false);
                        }
                        else
                        {
                            await manager!.StopForOwnerAsync(stopLogin).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        offline.Logger.LogError(ex, "Failed to stop offline session for {AccountLoginName}.", stopLogin);
                        return new(false, 500, "stop_failed", offline.PickupEnabled, false, "Failed to stop offline session.");
                    }

                    return new(true, 200, null, offline.PickupEnabled, true, "Offline session stopped.");

                case "return_to_town":
                    if (!request.Confirm)
                    {
                        return new(false, 400, HNMO.Interfaces.LiveErrorCodes.ConfirmRequired, offline.PickupEnabled, false, "Confirmation (confirm: true) is required.");
                    }

                    if (offline.AccountLoginName is not { Length: > 0 } townLogin)
                    {
                        return new(false, 409, HNMO.Interfaces.LiveErrorCodes.InvalidRequest, offline.PickupEnabled, false, "Offline session login is unavailable.");
                    }

                    var townStopHandler = stopOfflineAsync;
                    var townManager = offline.GameContext.OfflinePlayerManager;
                    if (townStopHandler is null && townManager is null)
                    {
                        return new(false, 503, HNMO.Interfaces.LiveErrorCodes.LiveViewDisabled, offline.PickupEnabled, false, "Offline player manager is unavailable.");
                    }

                    if (!offline.IsAlive)
                    {
                        return new(false, 409, HNMO.Interfaces.LiveErrorCodes.CharacterDead, offline.PickupEnabled, false, "The character is dead. Try again after it is revived.");
                    }

                    if (offline.CurrentMiniGame is not null || offline.DuelRoom is not null)
                    {
                        // A warp ends in the map of the event again.
                        return new(false, 409, HNMO.Interfaces.LiveErrorCodes.CharacterInEvent, offline.PickupEnabled, false, "The character is in an event. Try again after it.");
                    }

                    if (PlugIns.HnmoWarpGuard.SafeTownRefusal(offline) is { } safeTownRefusal)
                    {
                        return new(false, 409, HNMO.Interfaces.LiveErrorCodes.CharacterInEvent, offline.PickupEnabled, false, PlugIns.HnmoWarpGuard.TextFor(offline, safeTownRefusal));
                    }

                    if (warpToSafezoneAsync is not null)
                    {
                        try
                        {
                            await warpToSafezoneAsync(offline).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            offline.Logger.LogError(ex, "Failed to warp offline session {AccountLoginName} to safe zone.", townLogin);
                            return new(false, 500, "warp_failed", offline.PickupEnabled, false, "Failed to return character to town.");
                        }
                    }

                    try
                    {
                        if (townStopHandler is not null)
                        {
                            await townStopHandler(townLogin).ConfigureAwait(false);
                        }
                        else
                        {
                            await townManager!.StopForOwnerAsync(townLogin).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        offline.Logger.LogError(ex, "Failed to stop offline session for {AccountLoginName} after returning to town.", townLogin);
                        return new(false, 500, "stop_failed", offline.PickupEnabled, false, "Failed to stop offline session after returning to town.");
                    }

                    return new(true, 200, null, offline.PickupEnabled, true, "Returned to town and stopped offline session.");

                default:
                    return new(false, 400, HNMO.Interfaces.LiveErrorCodes.InvalidRequest, offline.PickupEnabled, false, "Unknown control action.");
            }
        }
        finally
        {
            try
            {
                offline._controlGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Player disposed while control ran.
            }
        }
    }

    /// <summary>
    /// Warps the character to its safe zone.
    /// </summary>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">The character didn't get there, for example because the map is closed.</exception>
    public async Task ReturnToTownAsync()
    {
        // The warp itself doesn't tell when it did nothing. There is no game client to wait for: the character enters the map during the warp.
        var hasArrived = false;
        this.PlayerEnteredMap += OnEnteredMap;
        try
        {
            await this.WarpToSafezoneAsync().ConfigureAwait(false);
        }
        finally
        {
            this.PlayerEnteredMap -= OnEnteredMap;
        }

        if (!hasArrived)
        {
            throw new InvalidOperationException("The character could not be warped to the safe zone.");
        }

        void OnEnteredMap(object? sender, (Player Player, GameMap Map) args) => hasArrived = true;
    }

    private async ValueTask SetupCharacterAsync(Character character)
    {
        await this.GameContext.AddPlayerAsync(this).ConfigureAwait(false);
        await this.SetSelectedCharacterAsync(character).ConfigureAwait(false);
    }

    /// <summary>
    /// How often (and how recently) a specific player killed this bot.
    /// </summary>
    private sealed record DeathRecord(int Count, DateTime LastDeathUtc);

    /// <summary>
    /// A revenge for a death by a player's hand: pending while <see cref="ExpiresAtUtc"/> is null
    /// (the bot has not respawned yet), armed and running once it is set.
    /// </summary>
    private sealed record RevengeState(Player Killer, Point DeathPosition, GameMapDefinition DeathMap, DateTime? ExpiresAtUtc);

    /// <summary>
    /// A death site the bot avoids when picking hunting grounds, after repeated deaths there.
    /// </summary>
    private sealed record DeathSite(Point Position, GameMapDefinition Map, DateTime AvoidUntilUtc);

    /// <summary>
    /// The most recent aggression against this bot: who attacked and when.
    /// </summary>
    private sealed record Aggression(Player Aggressor, DateTime AtUtc);
}
