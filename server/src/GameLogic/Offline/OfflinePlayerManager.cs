// <copyright file="OfflinePlayerManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Views.Login;

/// <summary>
/// Manages active <see cref="OfflinePlayer"/> sessions.
/// </summary>
public sealed class OfflinePlayerManager
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, OfflinePlayer> _activePlayers =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _offTradeLogins =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a snapshot of all currently active offline players.
    /// </summary>
    public IReadOnlyCollection<OfflinePlayer> OfflinePlayers
        => this._activePlayers.Values.ToList();

    /// <summary>
    /// Starts an offline player session by replacing the real player with a copy.
    /// </summary>
    /// <param name="realPlayer">The real player who typed the command.</param>
    /// <param name="loginName">The pre-validated account login name.</param>
    /// <returns><c>true</c> if the offline session was started successfully.</returns>
    public ValueTask<bool> StartAsync(Player realPlayer, string loginName) =>
        this.StartAsync(realPlayer, loginName, featureGate: null);

    /// <summary>
    /// Starts an offline leveling session after verifying <c>ultimate-autoplay:offlevel</c> is allowed.
    /// </summary>
    /// <param name="realPlayer">The real player who typed the command.</param>
    /// <param name="loginName">The pre-validated account login name.</param>
    /// <param name="featureGate">Optional feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns><c>true</c> if the offline session was started successfully.</returns>
    public ValueTask<bool> StartAsync(Player realPlayer, string loginName, IHubFeatureGate? featureGate)
    {
        if (!(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed("ultimate-autoplay:offlevel"))
        {
            return ValueTask.FromResult(false);
        }

        return this.StartSessionAsync(
            realPlayer,
            loginName,
            isOffTrade: false,
            () => this.TryChargeInitialZenCost(realPlayer),
            (sentinel, characterName) => sentinel.InitializeAsync(loginName, characterName));
    }

    /// <summary>
    /// Starts an offline shop (<c>/offtrade</c>) session without auto-play helper combat AI or auto-play helper Zen fee.
    /// </summary>
    /// <param name="realPlayer">The real player starting <c>/offtrade</c>.</param>
    /// <param name="loginName">The pre-validated account login name.</param>
    /// <param name="maxDurationHours">Maximum duration in hours (<c>0</c> = unlimited).</param>
    /// <param name="stopWhenSoldOut">Whether to stop the session when the last store item sells.</param>
    /// <returns><c>true</c> if the offline trade session was started successfully.</returns>
    public ValueTask<bool> StartOffTradeAsync(Player realPlayer, string loginName, int maxDurationHours, bool stopWhenSoldOut) =>
        this.StartSessionAsync(
            realPlayer,
            loginName,
            isOffTrade: true,
            null,
            (sentinel, characterName) => sentinel.InitializeOffTradeAsync(loginName, characterName, maxDurationHours, stopWhenSoldOut));

    /// <summary>
    /// Stops active non-<c>/offtrade</c> offline leveling sessions when <c>ultimate-autoplay:offlevel</c> is disabled.
    /// </summary>
    /// <param name="featureGate">Optional feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns>The number of offline leveling sessions stopped.</returns>
    public async ValueTask<int> StopDisallowedOffLevelSessionsAsync(IHubFeatureGate? featureGate = null)
    {
        if ((featureGate ?? HubFeatureGate.Default).IsFeatureAllowed("ultimate-autoplay:offlevel"))
        {
            return 0;
        }

        var toStop = this._activePlayers
            .Where(kv => !kv.Value.IsOffTrade && !this._offTradeLogins.ContainsKey(kv.Key))
            .Select(kv => kv.Key)
            .ToList();
        foreach (var login in toStop)
        {
            await this.StopAsync(login).ConfigureAwait(false);
        }

        return toStop.Count;
    }

    /// <summary>
    /// Stops and removes the offline session for the given account if one exists.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    public async ValueTask StopAsync(string loginName)
    {
        this._offTradeLogins.TryRemove(loginName, out _);
        if (!this._activePlayers.TryRemove(loginName, out var offlinePlayer))
        {
            // The session might have been started and stopped outside the manager (e.g. in tests).
            return;
        }

        try
        {
            await offlinePlayer.StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            offlinePlayer.Logger.LogError(ex, "Error stopping offline player session for {0}.", loginName);
        }
        finally
        {
            await offlinePlayer.GameContext.RemovePlayerAsync(offlinePlayer).ConfigureAwait(false);
            await offlinePlayer.DisposeAsync().ConfigureAwait(false);
            LicensedPlayerLimit.ReleaseSlot(offlinePlayer, loginName);
        }
    }

    /// <summary>
    /// Stops the offline session, because the owner of the account asked for it or plays again. Then nobody has to be
    /// told that the character left the game.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    public ValueTask StopForOwnerAsync(string loginName)
    {
        if (this._activePlayers.TryGetValue(loginName, out var offlinePlayer))
        {
            offlinePlayer.LiveSessionTracker.LeftOnPurpose = true;
        }

        return this.StopAsync(loginName);
    }

    /// <summary>
    /// Stops the offline session of the account, because the account logs in on another game server of this program.
    /// Only a session which holds the account at the login server is stopped; it saves the character and then logs
    /// the account off, and the returned task completes after that. Players which are really in the game aren't
    /// touched.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <returns><c>true</c>, when an offline session of the account was found and stopped.</returns>
    public async ValueTask<bool> StopForLoginOnOtherServerAsync(string loginName)
    {
        if (!this._activePlayers.TryGetValue(loginName, out var offlinePlayer)
            || offlinePlayer.IsTemplatePlayer
            || !string.Equals(offlinePlayer.LoginServerRegistration, loginName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        offlinePlayer.Logger.LogInformation("Stopping the offline session of [{Username}], because the account logs in on another game server.", loginName);
        await this.StopForOwnerAsync(loginName).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Returns whether an offline player session is currently active for <paramref name="loginName"/>.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    public bool IsActive(string loginName) => this._activePlayers.ContainsKey(loginName);

    /// <summary>
    /// Tries to get the active offline player for the given account login name.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="player">The offline player, if found.</param>
    /// <returns><c>true</c> if an active session exists; otherwise <c>false</c>.</returns>
    public bool TryGetPlayer(string loginName, out OfflinePlayer? player)
        => this._activePlayers.TryGetValue(loginName, out player);

    /// <summary>
    /// Adds an offline player session which was started outside of the manager.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="offlinePlayer">The offline player.</param>
    /// <returns><c>true</c> if the account had no active session yet.</returns>
    /// <remarks>
    /// For tests: a session which is started by <see cref="StartAsync"/> needs a player in the game,
    /// with its account and character loaded.
    /// </remarks>
    internal bool TryAdd(string loginName, OfflinePlayer offlinePlayer)
        => this.TryAdd(loginName, offlinePlayer, isOffTrade: false);

    internal bool TryAdd(string loginName, OfflinePlayer offlinePlayer, bool isOffTrade)
    {
        if (!this._activePlayers.TryAdd(loginName, offlinePlayer))
        {
            return false;
        }

        if (isOffTrade)
        {
            this._offTradeLogins[loginName] = 0;
        }

        return true;
    }

    private async ValueTask<bool> StartSessionAsync(
        Player realPlayer,
        string loginName,
        bool isOffTrade,
        Func<bool>? chargeFee,
        Func<OfflinePlayer, string, ValueTask<bool>> initializer)
    {
        var characterName = realPlayer.SelectedCharacter?.Name;

        if (string.IsNullOrEmpty(characterName))
        {
            return false;
        }

        var sentinel = new OfflinePlayer(realPlayer.GameContext);

        // Atomically claim the slot to prevent racing during initialization.
        if (!this._activePlayers.TryAdd(loginName, sentinel))
        {
            await sentinel.DisposeAsync().ConfigureAwait(false);
            return false;
        }

        if (isOffTrade)
        {
            this._offTradeLogins[loginName] = 0;
        }

        if (chargeFee is not null && !chargeFee())
        {
            await this.RemoveAndDisposeAsync(loginName, sentinel).ConfigureAwait(false);
            return false;
        }

        try
        {
            await this.TransitionToOfflineAsync(realPlayer, sentinel, loginName).ConfigureAwait(false);

            if (!await initializer(sentinel, characterName).ConfigureAwait(false))
            {
                await this.RemoveAndDisposeAsync(loginName, sentinel).ConfigureAwait(false);
                return false;
            }

            return true;
        }
        catch
        {
            await this.RemoveAndDisposeAsync(loginName, sentinel).ConfigureAwait(false);
            throw;
        }
    }

    private async ValueTask TransitionToOfflineAsync(Player realPlayer, OfflinePlayer sentinel, string loginName)
    {
        // Send a close-game packet so the client exits cleanly without auto-reconnecting.
        // DisconnectAsync will then fire PlayerDisconnected, which triggers
        // RemovePlayerAsync (player list cleanup) and OnPlayerDisconnectedAsync (dispose).
        await realPlayer.InvokeViewPlugInAsync<ILogoutPlugIn>(p => p.LogoutAsync(LogoutType.CloseGame)).ConfigureAwait(false);

        // Preserve the licensed player slot while the offline session remains in the world.
        if (!realPlayer.IsTemplatePlayer && realPlayer.Account is not { IsBot: true })
        {
            LicensedPlayerLimit.TransferToOffline(realPlayer, sentinel, loginName);
        }

        // The account stays logged in at the login server while the offline session runs: the registration moves to
        // the offline player, so the disconnect below doesn't log it off. The offline player logs it off when its
        // session ends, after its last save (see OfflinePlayer.InternalDisconnectAsync); a login on any game server of
        // this program stops the session first and loads the character after that (see LoginAction). Logging it off here let a login on another game server of this
        // program load the character while the offline session still played it, and the two loads saved over each
        // other (e.g. the older Zen over the newer).
        MoveLoginServerRegistration(realPlayer, sentinel);

        await realPlayer.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Moves the registration at the login server from the real player to the offline player which continues its session.
    /// </summary>
    /// <param name="realPlayer">The real player, which leaves the game.</param>
    /// <param name="sentinel">The offline player.</param>
    private static void MoveLoginServerRegistration(Player realPlayer, OfflinePlayer sentinel)
    {
        if (realPlayer.ReleaseLoginServerRegistration() is { } loginName)
        {
            sentinel.SetLoginServerRegistration(loginName);
        }

        if (realPlayer.ReleaseSharedSeasonClaim() is { } claim)
        {
            sentinel.SetSharedSeasonClaim(claim);
        }
    }

    /// <summary>
    /// Calculates and deducts the initial Zen cost for starting an offline player session.
    /// The cost is based on the first auto-play helper cost stage multiplied by the player's total level.
    /// </summary>
    /// <param name="player">The player to charge.</param>
    /// <returns><c>true</c> if the cost was successfully charged or no cost applies; otherwise <c>false</c>.</returns>
    private bool TryChargeInitialZenCost(Player player)
    {
        var initialCost = this.CalculateInitialZenCost(player);

        return initialCost <= 0 || player.TryRemoveMoney(initialCost);
    }

    /// <summary>
    /// Calculates the initial Zen cost for the given player based on the auto-play helper configuration
    /// and the player's combined normal and master level.
    /// </summary>
    /// <param name="player">The player for whom to calculate the cost.</param>
    /// <returns>The Zen amount to charge; 0 if no cost applies.</returns>
    private int CalculateInitialZenCost(Player player)
    {
        var config = player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration
                     ?? new MuHelperConfiguration();

        var costPerStage = config.CostPerStage.FirstOrDefault();
        if (costPerStage <= 0)
        {
            return 0;
        }

        var totalLevel = player.Level + (int)(player.Attributes?[Stats.MasterLevel] ?? 0);

        return costPerStage * totalLevel;
    }

    /// <summary>
    /// Removes the sentinel entry from the active players dictionary and disposes the ghost.
    /// Used when startup fails before the ghost is fully initialized. The ghost is already part of the
    /// game context when the failure happened after <see cref="Player.SetSelectedCharacterAsync"/> was
    /// reached, and it is never disconnected on this path - the disposal takes it out of the player
    /// list (see <see cref="Player.DisposeAsyncCore"/>).
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="sentinel">The ghost player to dispose.</param>
    private async ValueTask RemoveAndDisposeAsync(string loginName, OfflinePlayer sentinel)
    {
        this._offTradeLogins.TryRemove(loginName, out _);
        this._activePlayers.TryRemove(loginName, out _);
        LicensedPlayerLimit.ReleaseSlot(sentinel, loginName);
        await sentinel.DisposeAsync().ConfigureAwait(false);
    }
}