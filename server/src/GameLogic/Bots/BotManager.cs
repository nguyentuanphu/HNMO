// <copyright file="BotManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameLogic.Offline;
using HNMO.PlugIns;

/// <summary>
/// Manages the lifecycle of server-side bots.
/// </summary>
/// <remarks>
/// A bot reuses the connection-less <see cref="OfflinePlayer"/> together with its MU Helper AI,
/// but is spawned in a fully standalone way: the account is loaded fresh in the bot's own
/// persistence context (see <see cref="OfflinePlayer.InitializeAsync"/>), so there is no
/// cross-context attach of entities owned by another player - which is the root cause of the
/// known data-corruption issue of the <c>/offlevel</c> handover. Because each bot drives a
/// distinct character in its own context, several bots can animate different characters of the
/// same account at once (the shared account row is only attached, never modified).
/// </remarks>
public sealed class BotManager
{
    private readonly ConcurrentDictionary<string, BotPlayer> _bots = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<BotPlayer> _disconnectedToDispose = new();
    private readonly ConcurrentQueue<(string Login, byte Slot)> _disconnectedRespawns = new();
    private readonly object _policyWatcherLock = new();
    private PolicyWatcher? _policyWatcher;
    private int _stopInProgress;

    /// <summary>
    /// Gets a snapshot of the currently active bots.
    /// </summary>
    public IReadOnlyCollection<BotPlayer> Bots => this._bots.Values.ToList();

    /// <summary>
    /// Gets the number of currently active bots, without taking a snapshot of them - the periodic task
    /// asks every second whether there is anything to stop.
    /// </summary>
    public int BotCount => this._bots.Count;

    /// <summary>
    /// Spawns a bot which drives a specific character of the given account.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="loginName">The login name of an existing account.</param>
    /// <param name="characterSlot">The character slot to drive; <c>null</c> drives the first character by slot.</param>
    /// <param name="allowNonBotAccount">
    /// Whether an account without <see cref="DataModel.Entities.Account.IsBot"/> set may be driven
    /// (reserved exclusively for explicit proof-of-concept accounts). Generated bot slots leave this
    /// <c>false</c> so a real player account whose login name collides with a generated name is never
    /// taken over.
    /// </param>
    /// <returns><c>true</c> if a bot was started; <c>false</c> if it could not be started or was already active.</returns>
    public async ValueTask<bool> SpawnBotAsync(IGameContext gameContext, string loginName, byte? characterSlot = null, bool allowNonBotAccount = false)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        ArgumentNullException.ThrowIfNull(gameContext);
        if (gameContext is not BotTestWorld)
        {
            this.EnsurePolicyWatcher(gameContext.PlugInManager);
        }

        if (gameContext is not BotTestWorld && !HubFeatureGate.Default.IsFeatureAllowed("scale-bots:ai-bots"))
        {
            return false;
        }

        var bot = new BotPlayer(gameContext);
        var added = false;
        string? key = null;
        try
        {
            // Load the account through the bot's OWN persistence context (no cross-context attach).
            var account = await bot.PersistenceContext.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
            if (account is { IsBot: false } && !allowNonBotAccount)
            {
                bot.Logger.LogWarning("Refusing to spawn generated bot on non-bot account '{LoginName}'.", loginName);
                await bot.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            var character = characterSlot is { } slot
                ? account?.Characters.FirstOrDefault(c => c.CharacterSlot == slot)
                : account?.Characters.OrderBy(c => c.CharacterSlot).FirstOrDefault();
            if (account is null || character is null)
            {
                bot.Logger.LogWarning("Bot account '{LoginName}' (slot {Slot}) could not be loaded or has no character.", loginName, characterSlot);
                await bot.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            if (!account.IsBot
                && !await this.TryClaimNonBotSessionAsync(gameContext, bot, account.LoginName).ConfigureAwait(false))
            {
                await bot.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            key = GetKey(loginName, character.CharacterSlot);
            if (!this._bots.TryAdd(key, bot))
            {
                // Already animating this character.
                await bot.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            added = true;
            var capturedKey = key;
            var capturedSlot = character.CharacterSlot;
            bot.PlayerDisconnected += _ =>
            {
                // Intentional stops (StopAllAsync, StopRandomBotAsync, RestartBotAsync) remove the key
                // from _bots before disconnecting. An unexpected external disconnect finds it still present
                // and queues delayed disposal plus a respawn on the next maintenance pass.
                if (this._bots.TryRemove(capturedKey, out var current) && ReferenceEquals(current, bot))
                {
                    this._disconnectedToDispose.Enqueue(bot);
                    this._disconnectedRespawns.Enqueue((loginName, capturedSlot));
                }

                return ValueTask.CompletedTask;
            };

            // Provide AI settings so the bot actually hunts (a missing config means a single-tile range).
            bot.MuHelperSettings = new BotMuHelperSettings();

            if (!await bot.InitializeAsync(loginName, character.Name).ConfigureAwait(false))
            {
                await this.RemoveAndDisposeAsync(key, bot).ConfigureAwait(false);
                return false;
            }

            BotSkillProgressionPlugIn.CatchUpPendingProgress(bot);

            bot.Logger.LogDebug("Bot started for account '{LoginName}', character '{Character}'.", loginName, character.Name);
            return true;
        }
        catch (Exception ex)
        {
            bot.Logger.LogError(ex, "Failed to spawn bot for account '{LoginName}' (slot {Slot}).", loginName, characterSlot);
            if (added && key is not null)
            {
                await this.RemoveAndDisposeAsync(key, bot).ConfigureAwait(false);
            }
            else
            {
                await bot.DisposeAsync().ConfigureAwait(false);
            }

            return false;
        }
    }

    /// <summary>
    /// Stops and removes all currently active bots.
    /// </summary>
    /// <returns>The task.</returns>
    public async ValueTask StopAllAsync()
    {
        foreach (var key in this._bots.Keys.ToList())
        {
            if (this._bots.TryRemove(key, out var bot))
            {
                await StopAndDisposeAsync(bot, key, "shutdown").ConfigureAwait(false);
            }
        }

        while (this._disconnectedRespawns.TryDequeue(out _))
        {
        }

        while (this._disconnectedToDispose.TryDequeue(out var disconnectedBot))
        {
            try
            {
                await disconnectedBot.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                disconnectedBot.Logger.LogWarning(ex, "Error while disposing disconnected bot '{Name}'.", disconnectedBot.Name);
            }
        }
    }

    /// <summary>
    /// Determines whether the given character of the given account is currently animated by a bot.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="slot">The character slot.</param>
    public bool IsActive(string loginName, byte slot) => this._bots.ContainsKey(GetKey(loginName, slot));

    /// <summary>
    /// Stops one randomly chosen bot (used by the presence rotation, so the population ebbs and flows
    /// like a real player base). A bot in a party with a player stays: nobody leaves their group just like that. The bot leaves its party cleanly first, then disconnects - which also
    /// saves its progress, like a regular logout.
    /// </summary>
    /// <param name="select">Selects the bot by its account and character slot; every one has the same chance without it.</param>
    /// <param name="leavesLast">Tells which bots only leave when no other one can; <c>null</c> for none.</param>
    /// <returns>The name of the stopped bot's character, or null if no bot could leave.</returns>
    public async ValueTask<string?> StopRandomBotAsync(Func<IReadOnlyList<(string Login, byte Slot)>, (string Login, byte Slot)>? select = null, Func<BotPlayer, bool>? leavesLast = null)
    {
        var free = this._bots.Where(entry => !BotPartyHandler.HasHumanCompanion(entry.Value)).ToList();
        if (leavesLast is not null && free.Where(entry => !leavesLast(entry.Value)).ToList() is { Count: > 0 } others)
        {
            free = others;
        }

        var candidates = free
            .Select(entry => entry.Key)
            .Select(k => (Login: k[..k.LastIndexOf('/')], Slot: byte.Parse(k.AsSpan(k.LastIndexOf('/') + 1), System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();
        var selected = select is null ? candidates.SelectRandom() : select(candidates);
        var key = selected.Login is null ? null : GetKey(selected.Login, selected.Slot);
        if (key is null || !this._bots.TryRemove(key, out var bot))
        {
            return null;
        }

        var name = bot.Name;
        if (bot.IsDisposed || bot.IsDisposing)
        {
            // Already torn down concurrently (e.g. by the server shutdown disconnecting it) -
            // nothing left to stop or dispose.
            return name;
        }

        try
        {
            if (bot.Party is { } party)
            {
                await party.KickMySelfAsync(bot).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // A failed party goodbye must not skip the stop below - the party cleans up a
            // disconnected member itself.
            bot.Logger.LogWarning(ex, "Bot '{Key}' couldn't leave its party for the presence rotation.", key);
        }

        await StopAndDisposeAsync(bot, key, "presence rotation").ConfigureAwait(false);
        return name;
    }

    /// <summary>
    /// Stops the given bot like a regular logout and immediately brings the same character back
    /// online - the ghost equivalent of a player relogging. Used after the master evolution: the
    /// master class's base attributes (master experience rate, master points per level) and the
    /// master level stat are only mounted when the character enters the world, so the class change
    /// must be followed by a fresh world entry before master experience can flow.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="bot">The bot to restart.</param>
    /// <returns><c>true</c> if the bot came back online.</returns>
    public async ValueTask<bool> RestartBotAsync(IGameContext gameContext, BotPlayer bot)
    {
        // Captured before the stop - the disposed bot loses its account and character.
        var loginName = bot.Account?.LoginName;
        var allowNonBotAccount = bot.Account is { IsBot: false };
        var characterSlot = bot.SelectedCharacter?.CharacterSlot;
        if (loginName is null
            || characterSlot is not { } slot
            || !this._bots.TryRemove(GetKey(loginName, slot), out var removed))
        {
            return false;
        }

        if (removed.IsDisposed || removed.IsDisposing)
        {
            // Already torn down concurrently (e.g. by the server shutdown disconnecting it) - no
            // stop or dispose left to do, just bring the character back online.
            return await this.SpawnBotAsync(gameContext, loginName, slot, allowNonBotAccount).ConfigureAwait(false);
        }

        if (removed.Party is { } party)
        {
            try
            {
                await party.KickMySelfAsync(removed).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A failed party goodbye must not skip the stop below - the party cleans up a
                // disconnected member itself.
                removed.Logger.LogWarning(ex, "Bot '{Login}/{Slot}' couldn't leave its party for the restart.", loginName, slot);
            }
        }

        try
        {
            await removed.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The old instance may still be (partially) alive - put it back under management and
            // don't spawn a second player driving the same character (two persistence contexts
            // saving one character would be last-write-wins data loss). Retried on a later pass.
            removed.Logger.LogError(ex, "Error while stopping bot '{Login}/{Slot}' for a restart; keeping the old instance.", loginName, slot);
            this._bots.TryAdd(GetKey(loginName, slot), removed);
            return false;
        }

        // The stopped instance is done for good - release its persistence context and the tracked
        // account graph before the fresh one loads them again.
        try
        {
            await removed.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            removed.Logger.LogWarning(ex, "Error while disposing bot '{Login}/{Slot}' for a restart; spawning a fresh instance anyway.", loginName, slot);
        }

        return await this.SpawnBotAsync(gameContext, loginName, slot, allowNonBotAccount).ConfigureAwait(false);
    }

    /// <summary>
    /// Disposes bots that disconnected unexpectedly and brings them back online.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="failedRespawns">Optional collection receiving any bots that could not be spawned yet.</param>
    /// <returns>The number of disconnected bots brought back online.</returns>
    public async ValueTask<int> RespawnDisconnectedAsync(IGameContext gameContext, ICollection<(string Login, byte Slot)>? failedRespawns = null)
    {
        while (this._disconnectedToDispose.TryDequeue(out var disconnectedBot))
        {
            try
            {
                await disconnectedBot.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                disconnectedBot.Logger.LogWarning(ex, "Error while disposing disconnected bot '{Name}'.", disconnectedBot.Name);
            }
        }

        var respawned = 0;
        var count = this._disconnectedRespawns.Count;
        for (var i = 0; i < count && this._disconnectedRespawns.TryDequeue(out var entry); i++)
        {
            if (this.IsActive(entry.Login, entry.Slot))
            {
                continue;
            }

            if (await this.SpawnBotAsync(gameContext, entry.Login, entry.Slot).ConfigureAwait(false))
            {
                respawned++;
            }
            else
            {
                failedRespawns?.Add(entry);
            }
        }

        return respawned;
    }

    /// <summary>
    /// Groups a share of the active bots into small hunting parties of level-wise similar characters.
    /// Members follow their leader, the elf heals the group, buffs are shared
    /// and the party experience bonus applies. The rest keeps hunting solo.
    /// </summary>
    /// <param name="gameContext">The game context (provides the party manager).</param>
    public async ValueTask FormPartiesAsync(IGameContext gameContext)
    {
        var candidates = this._bots.Values
            .Where(b => b.Party is null && b.Attributes is not null)
            .OrderBy(BotResetHandler.GetEffectiveLevel)
            .ToList();

        var formation = BotPartyComposer.Compose(candidates);
        await this.CreatePartiesAsync(gameContext, formation.Parties).ConfigureAwait(false);
        this.LogWaitingBuffers(formation.UnplacedBuffers);
    }

    private static string GetKey(string loginName, byte slot) => $"{loginName}/{slot}";

    /// <summary>
    /// Stops the bot like a regular logout (which saves its progress) and releases its resources.
    /// A stopped-but-not-disposed player keeps its persistence context - and with it the whole tracked
    /// account graph - alive; with the presence rotation stopping bots around the clock, that adds up
    /// to a leak. Mirrors the teardown of the <see cref="Offline.OfflinePlayerManager"/>: the removal
    /// from the game context normally happens through the disconnect event, and when the stop threw
    /// before it could raise that event, the disposal removes the bot as its own safety net (see
    /// <see cref="Player.DisposeAsyncCore"/>).
    /// </summary>
    private static async ValueTask StopAndDisposeAsync(BotPlayer bot, string key, string reason)
    {
        if (bot.IsDisposed || bot.IsDisposing)
        {
            // Already torn down concurrently (e.g. by the server shutdown disconnecting it) -
            // nothing left to stop or dispose.
            return;
        }

        try
        {
            await bot.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            bot.Logger.LogError(ex, "Error while stopping bot '{Key}' ({Reason}).", key, reason);
        }
        finally
        {
            try
            {
                await bot.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Disposal must not fail the teardown - e.g. Npgsql throws when the underlying
                // connection is still opening while it is being closed during a shutdown race.
                bot.Logger.LogWarning(ex, "Error while disposing bot '{Key}' ({Reason}).", key, reason);
            }
        }
    }

    private async ValueTask CreatePartiesAsync(IGameContext gameContext, IReadOnlyList<IReadOnlyList<OfflinePlayer>> parties)
    {
        foreach (var members in parties)
        {
            var party = gameContext.PartyManager.CreateParty();
            var added = 0;
            foreach (var member in members)
            {
                if (!await party.AddAsync(member).ConfigureAwait(false))
                {
                    break;
                }

                added++;
            }

            var leader = members[0];
            if (added < members.Count)
            {
                leader.Logger.LogWarning(
                    "Bot party around '{Leader}' lost {Missing} of {Count} members on join; they regroup on the next pass.",
                    leader.Name,
                    members.Count - added,
                    members.Count);
            }

            leader.Logger.LogDebug(
                "Formed bot party of {Count} around '{Leader}' (level {Level}).",
                added,
                leader.Name,
                BotResetHandler.GetEffectiveLevel(leader));
        }
    }

    private void LogWaitingBuffers(IReadOnlyList<OfflinePlayer> waitingBuffers)
    {
        foreach (var buffer in waitingBuffers)
        {
            buffer.Logger.LogDebug("Buffer '{Name}' found no party and hunts solo.", buffer.Name);
        }
    }

    private async ValueTask<bool> TryClaimNonBotSessionAsync(IGameContext gameContext, BotPlayer bot, string loginName)
    {
        if (gameContext.OfflinePlayerManager.IsActive(loginName))
        {
            bot.Logger.LogInformation("Skipping PoC bot for '{LoginName}': an offline player session is already active.", loginName);
            return false;
        }

        if (this._bots.Keys.Any(k => k.StartsWith($"{loginName}/", StringComparison.OrdinalIgnoreCase)))
        {
            bot.Logger.LogInformation("Skipping PoC bot for '{LoginName}': already animated by a bot.", loginName);
            return false;
        }

        var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        if (players.Any(p =>
            string.Equals(p.Account?.LoginName, loginName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.LoginServerRegistration, loginName, StringComparison.OrdinalIgnoreCase)))
        {
            bot.Logger.LogInformation("Skipping PoC bot for '{LoginName}': a session is already online.", loginName);
            return false;
        }

        if (gameContext is IGameServerContext gameServerContext)
        {
            if (!await gameServerContext.LoginServer.TryLoginAsync(loginName, gameServerContext.Id).ConfigureAwait(false))
            {
                bot.Logger.LogInformation("Skipping PoC bot for '{LoginName}': login server reports the account is already connected.", loginName);
                return false;
            }

            bot.SetLoginServerRegistration(loginName);
        }

        return true;
    }

    /// <summary>
    /// Drops a bot which never got as far as playing. It was already added to the game context if its
    /// initialization failed after <see cref="Player.SetSelectedCharacterAsync"/> was reached, and it is
    /// never disconnected on this path - the disposal takes it out of the player list (see
    /// <see cref="Player.DisposeAsyncCore"/>).
    /// </summary>
    /// <param name="key">The key of the bot.</param>
    /// <param name="bot">The bot to drop.</param>
    /// <summary>
    /// Attaches live policy and plugin-deactivation watchers so active bots log out cleanly whenever
    /// <see cref="BotFeaturePlugIn"/> is deactivated or <c>scale-bots:ai-bots</c> turns off.
    /// </summary>
    /// <param name="plugInManager">The plugin manager hosting <see cref="BotFeaturePlugIn"/>.</param>
    public void EnsurePolicyWatcher(PlugInManager plugInManager)
    {
        ArgumentNullException.ThrowIfNull(plugInManager);
        lock (this._policyWatcherLock)
        {
            if (this._policyWatcher is not null && this._policyWatcher.IsFor(plugInManager))
            {
                return;
            }

            this._policyWatcher?.Dispose();
            this._policyWatcher = new PolicyWatcher(this, plugInManager);
        }
    }

    private void TriggerStopOnPolicyRevoke()
    {
        if (Interlocked.CompareExchange(ref this._stopInProgress, 1, 0) != 0)
        {
            return;
        }

        _ = this.StopOnPolicyRevokeAsync();
    }

    private async Task StopOnPolicyRevokeAsync()
    {
        try
        {
            await this.StopAllAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Keep background revocation handlers from surfacing unobserved faults.
        }
        finally
        {
            Interlocked.Exchange(ref this._stopInProgress, 0);
        }
    }

    private sealed class PolicyWatcher : IDisposable
    {
        private readonly WeakReference<BotManager> _ownerRef;
        private readonly WeakReference<PlugInManager> _plugInManagerRef;
        private int _disposed;

        public PolicyWatcher(BotManager owner, PlugInManager plugInManager)
        {
            this._ownerRef = new WeakReference<BotManager>(owner);
            this._plugInManagerRef = new WeakReference<PlugInManager>(plugInManager);
            plugInManager.PlugInDeactivated += this.OnPlugInDeactivated;
            HubFeatureGate.Default.FeatureAvailabilityChanged += this.OnFeatureAvailabilityChanged;
        }

        public bool IsFor(PlugInManager plugInManager)
            => this._plugInManagerRef.TryGetTarget(out var current) && ReferenceEquals(current, plugInManager);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            HubFeatureGate.Default.FeatureAvailabilityChanged -= this.OnFeatureAvailabilityChanged;
            if (this._plugInManagerRef.TryGetTarget(out var manager))
            {
                manager.PlugInDeactivated -= this.OnPlugInDeactivated;
            }
        }

        private void OnPlugInDeactivated(object? sender, PlugInEventArgs e)
        {
            if (e.PlugInType != typeof(BotFeaturePlugIn))
            {
                return;
            }

            if (this._ownerRef.TryGetTarget(out var owner))
            {
                owner.TriggerStopOnPolicyRevoke();
            }
            else
            {
                this.Dispose();
            }
        }

        private void OnFeatureAvailabilityChanged(object? sender, EventArgs e)
        {
            if (HubFeatureGate.Default.IsFeatureAllowed("scale-bots:ai-bots"))
            {
                return;
            }

            if (this._ownerRef.TryGetTarget(out var owner))
            {
                owner.TriggerStopOnPolicyRevoke();
            }
            else
            {
                this.Dispose();
            }
        }
    }

    private async ValueTask RemoveAndDisposeAsync(string key, BotPlayer bot)
    {
        this._bots.TryRemove(key, out _);
        await bot.DisposeAsync().ConfigureAwait(false);
    }
}
