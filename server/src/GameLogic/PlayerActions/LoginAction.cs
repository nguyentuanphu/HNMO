// <copyright file="LoginAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views.Login;
using HNMO.Integrity;
using HNMO.Interfaces;
using Nito.AsyncEx;

/// <summary>
/// Action to log in a player to the game.
/// </summary>
public class LoginAction
{
    private static readonly ConditionalWeakTable<IGameServerContext, ConcurrentDictionary<string, AsyncLock>> LoginGates = new();

    private static int _templateCounter;

    private readonly BanManagerService? _banService;

    private readonly HubBrain.ReputationFeedGuard? _reputationFeedGuard;

    private readonly Func<string, string, bool> _passwordVerifier;

    /// <summary>Initializes a new instance of the <see cref="LoginAction"/> class.</summary>
    public LoginAction()
        : this(null, null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LoginAction"/> class with an explicit moderation store.</summary>
    /// <param name="banService">Isolated moderation service for testing.</param>
    internal LoginAction(BanManagerService banService)
        : this(banService, null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LoginAction"/> class with optional test seams.</summary>
    /// <param name="banService">Optional isolated moderation service for testing.</param>
    /// <param name="passwordVerifier">Optional BCrypt verifier delegate for testing.</param>
    /// <param name="reputationFeedGuard">Optional isolated reputation feed guard for testing.</param>
    internal LoginAction(BanManagerService? banService, Func<string, string, bool>? passwordVerifier, HubBrain.ReputationFeedGuard? reputationFeedGuard = null)
    {
        this._banService = banService;
        this._passwordVerifier = passwordVerifier ?? DefaultPasswordVerifier;
        this._reputationFeedGuard = reputationFeedGuard;
    }

    /// <summary>
    /// Gets how long a login waits for an offline session of its account to stop (it saves, then logs the account
    /// off) before the login is refused. The session still ends afterwards, and the client tries again.
    /// </summary>
    internal TimeSpan OfflineSessionStopTimeout { get; init; } = TimeSpan.FromSeconds(10);

    private BanManagerService BanService => this._banService ?? BanManagerService.SharedDefault;

    /// <summary>
    /// Logins the specified player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The username.</param>
    /// <param name="password">The password.</param>
    public async ValueTask LoginAsync(Player player, string username, string password)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());

        // Password guessing: reject already-locked attempts before hitting moderation or shared account DB lookups.
        var address = (player as IHasIpAddress)?.IpAddress;
        if (LoginAttemptGuard.IsLocked(username, address))
        {
            player.Logger.LogWarning("Login of [{Username}] refused: too many wrong passwords recently.", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionClosed3Fails)).ConfigureAwait(false);
            return;
        }

        if (await this.RefuseIfModerationBlockedAsync(player, username, address, (player as IHasClientMachineId)?.ClientMachineId).ConfigureAwait(false)
            || await RefuseIfMaintenanceModeAsync(player, username).ConfigureAwait(false))
        {
            return;
        }

        if (HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(password, DeveloperHub.StateFile, out var guardReason))
        {
            player.Logger.LogWarning("Login of [{Username}] refused: {Reason}", username, guardReason);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword)).ConfigureAwait(false);
            return;
        }

        var mirrorStatus = await EnsureSharedAccountMirroredAsync(player, username).ConfigureAwait(false);
        if (mirrorStatus == Seasons.SharedAccountMirrorStatus.AccountMissing)
        {
            // Run dummy BCrypt verify at real work factor and track failure identically to a wrong password
            // so missing accounts cannot be enumerated via timing or bypassed lockouts.
            _ = this._passwordVerifier(password ?? string.Empty, HNMO.Persistence.PasswordVerificationDefaults.DummyBCryptHash);
            RecordFailedPasswordAttempt(player, username, address);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword)).ConfigureAwait(false);
            return;
        }

        if (mirrorStatus is not Seasons.SharedAccountMirrorStatus.NotApplicable and not Seasons.SharedAccountMirrorStatus.Mirrored)
        {
            return;
        }

        var (state, backendError) = await this.AuthenticateAsync(player, username, password).ConfigureAwait(false);
        if (backendError)
        {
            // Not a wrong password: no failed login in the history, nothing counted for the wrong-password limit.
            return;
        }

        if (state is null)
        {
            RecordFailedPasswordAttempt(player, username, address);
            return;
        }

        LoginAttemptGuard.RecordSuccess(username);

        if (!await this.ValidateAccountStateAsync(player, state.Value, username).ConfigureAwait(false))
        {
            return;
        }

        var (success, account) = await this.TryEstablishSessionAsync(player, username, validateAccountStateAfterLoad: false).ConfigureAwait(false);
        await this.CompleteLoginAsync(player, username, success, account).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs in the specified player using a one-time website login ticket.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The username.</param>
    /// <param name="ticket">The one-time login ticket.</param>
    /// <param name="ticketStore">Optional ticket store (defaults to <see cref="WebLoginTicketStore.Shared"/>).</param>
    public ValueTask LoginWithTicketAsync(Player player, string username, string ticket, WebLoginTicketStore? ticketStore = null) =>
        this.LoginWithTicketAsync(
            player,
            username,
            ticket,
            ticketStore is not null
                ? () => new ValueTask<bool>(ticketStore.TryRedeem(username, ticket))
                : () => WebLoginTicketStore.Shared.TryRedeemAsync(username, ticket, HNMO.Persistence.SharedLoginTicketStore.Current));

    /// <summary>
    /// Logs in the specified player using a one-time website login ticket, redeemed by <paramref name="redeem"/>.
    /// Without a given store, the website's tickets may come from the shared store (both seasons' programs).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The username.</param>
    /// <param name="ticket">The one-time login ticket.</param>
    /// <param name="redeem">Redeems the ticket; an exception means the ticket store couldn't be reached.</param>
    /// <returns>The task.</returns>
    internal async ValueTask LoginWithTicketAsync(Player player, string username, string ticket, Func<ValueTask<bool>> redeem)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());

        var address = (player as IHasIpAddress)?.IpAddress;
        if (LoginAttemptGuard.IsLocked(username, address))
        {
            player.Logger.LogWarning("Ticket login of [{Username}] refused: too many wrong attempts recently.", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionClosed3Fails)).ConfigureAwait(false);
            return;
        }

        if (await this.RefuseIfModerationBlockedAsync(player, username, address, (player as IHasClientMachineId)?.ClientMachineId).ConfigureAwait(false)
            || await RefuseIfMaintenanceModeAsync(player, username).ConfigureAwait(false))
        {
            return;
        }

        if (HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(ticket, DeveloperHub.StateFile, out var guardReason))
        {
            player.Logger.LogWarning("Ticket login of [{Username}] refused: {Reason}", username, guardReason);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword)).ConfigureAwait(false);
            return;
        }

        bool redeemed;
        try
        {
            redeemed = await redeem().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The ticket store is out of reach: not a rejected ticket, so nothing is counted against the account.
            player.Logger.LogError(ex, "Couldn't check the website login ticket of [{Username}]; not counted as a failed login.", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            return;
        }

        if (!redeemed)
        {
            player.Logger.LogInformation("Invalid, expired, or already used login ticket for [{Username}].", username);
            PlugIns.AccountSafety.AccountSafetyPlugIn.RecordFailedLogin(player, username);
            if (LoginAttemptGuard.RecordFailure(username, address))
            {
                player.Logger.LogWarning("Logins of [{Username}] (address {Address}) locked for {Minutes} minutes after too many failed attempts.", username, address, LoginAttemptGuard.LockTime.TotalMinutes);
            }

            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword)).ConfigureAwait(false);
            return;
        }

        LoginAttemptGuard.RecordSuccess(username);

        var mirrorStatus = await EnsureSharedAccountMirroredAsync(player, username).ConfigureAwait(false);
        if (mirrorStatus == Seasons.SharedAccountMirrorStatus.AccountMissing)
        {
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword)).ConfigureAwait(false);
            return;
        }

        if (mirrorStatus is not Seasons.SharedAccountMirrorStatus.NotApplicable and not Seasons.SharedAccountMirrorStatus.Mirrored)
        {
            return;
        }

        var (success, account) = await this.TryEstablishSessionAsync(player, username, validateAccountStateAfterLoad: true).ConfigureAwait(false);
        await this.CompleteLoginAsync(player, username, success, account).ConfigureAwait(false);
    }

    /// <summary>Remembers the sign-in for the clean-up of inactive accounts; the player neither waits for it nor sees a failure.</summary>
    private static void RecordLastLogin(Player player, string loginName)
        => _ = Task.Run(() =>
        {
            try
            {
                AccountLastLogin.Record(loginName, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                player.Logger.LogWarning(ex, "Couldn't remember the sign-in time of [{Username}].", loginName);
            }
        });

    private static bool DefaultPasswordVerifier(string password, string hash) =>
        BCrypt.Net.BCrypt.Verify(password, hash);

    private static void RecordFailedPasswordAttempt(Player player, string username, string? address)
    {
        PlugIns.AccountSafety.AccountSafetyPlugIn.RecordFailedLogin(player, username);
        if (LoginAttemptGuard.RecordFailure(username, address))
        {
            player.Logger.LogWarning("Logins of [{Username}] (address {Address}) locked for {Minutes} minutes after too many wrong passwords.", username, address, LoginAttemptGuard.LockTime.TotalMinutes);
        }
    }

    /// <summary>
    /// On a secondary realm (Season 9 / Arena / Classic), verifies and mirrors the shared account before login checks it.
    /// Change #506 (7815347054 item 3, fail closed):
    /// <list type="bullet">
    /// <item>When the shared database responds cleanly that the account does not exist (<see cref="Seasons.SharedAccountMirrorStatus.AccountMissing"/>),
    /// returns that status so the caller fails closed (password login runs dummy BCrypt, records a failure attempt, and reports <see cref="LoginResult.InvalidPassword"/>).</item>
    /// <item>When shared verification cannot reach or read the shared database (<see cref="Seasons.SharedAccountMirrorStatus.Unavailable"/>)
    /// or fails to save the local realm mirror (<see cref="Seasons.SharedAccountMirrorStatus.SaveFailed"/>),
    /// refuses with <see cref="LoginResult.ConnectionError"/> ("server busy").</item>
    /// </list>
    /// Applies identically to regular and Game Master accounts; nothing happens on Season 6.3 primary.
    /// </summary>
    private static async ValueTask<Seasons.SharedAccountMirrorStatus> EnsureSharedAccountMirroredAsync(Player player, string username)
    {
        var store = HNMO.Persistence.SharedAccountStore.Current;
        if (store is null && !HNMO.Interfaces.HnmoSeasonInstance.UsesSeparateSharedDatabase())
        {
            return Seasons.SharedAccountMirrorStatus.NotApplicable;
        }

        try
        {
            var status = await Seasons.SeasonSharedAccounts.MirrorDetailedAsync(
                store,
                () => player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration),
                username,
                takeCoins: false).ConfigureAwait(false);
            switch (status)
            {
                case Seasons.SharedAccountMirrorStatus.NotApplicable:
                case Seasons.SharedAccountMirrorStatus.Mirrored:
                    return status;
                case Seasons.SharedAccountMirrorStatus.AccountMissing:
                    player.Logger.LogWarning("Secondary realm login of [{Username}] refused (fail closed): account does not exist in shared database.", username);
                    return status;
                default:
                    player.Logger.LogError("Secondary realm login of [{Username}] refused (fail closed): shared account verification status {Status}.", username, status);
                    await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
                    return status;
            }
        }
        catch (HNMO.Persistence.AccountLoginCaseConflictException ex)
        {
            player.Logger.LogWarning("Secondary realm login of [{Username}] refused (fail closed): duplicate accounts differ only by letter case.", username);
            await SendCaseConflictNoticeAndRefuseAsync(player, ex).ConfigureAwait(false);
            return Seasons.SharedAccountMirrorStatus.Unavailable;
        }
    }

    private static async ValueTask ReleaseLoginServerRegistrationAsync(Player player)
    {
        SeasonLoginTracker.Current.Release(player.ReleaseSharedSeasonClaim(), player.Logger);

        if (player.ReleaseLoginServerRegistration() is not { } loginName
            || player.GameContext is not IGameServerContext gameServerContext)
        {
            return;
        }

        try
        {
            await gameServerContext.LoginServer.LogOffAsync(loginName, gameServerContext.Id).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Couldn't log off [{Username}] at the login server after the failed login.", loginName);
        }
    }

    private static bool TryAcquireSharedSeasonClaim(Player player, string username)
    {
        if (SeasonLoginTracker.Current.TryAcquire(username, player.Logger, out var claim))
        {
            player.SetSharedSeasonClaim(claim);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Reserves a place for the player on the game server, see <see cref="IGameContext.TryReserveLoginPlace"/>.
    /// </summary>
    /// <param name="player">The player which logs in. It's not logged in yet, so it isn't counted.</param>
    /// <param name="gameServerContext">The game server context.</param>
    /// <param name="username">The username.</param>
    /// <param name="replacedPlayer">The logged in player whose place the player takes over, e.g. its offline player.</param>
    /// <returns>The reservation, or <c>null</c> when the game server is full.</returns>
    /// <remarks>
    /// Only logged in players and logins in progress take a place, so connections which stay at the
    /// login screen don't.
    /// </remarks>
    private static IDisposable? TryReservePlace(Player player, IGameServerContext gameServerContext, string username, Player? replacedPlayer)
    {
        var maximumPlayers = gameServerContext.ServerConfiguration.MaximumPlayers;
        var (reservation, occupiedPlaces) = gameServerContext.TryReserveLoginPlace(maximumPlayers, replacedPlayer);
        if (reservation is not null)
        {
            return reservation;
        }

        player.Logger.LogInformation(
            "Login of [{Username}] refused, because the game server is full: {OccupiedPlaces} of {MaximumPlayers} players are logged in or logging in.",
            username,
            occupiedPlaces,
            maximumPlayers);
        return null;
    }

    /// <summary>Template accounts can be logged in several times at once, so each session has its own name in the folder's list.</summary>
    private static string TemplatePlace(string username) => $"{username}*{Guid.NewGuid():N}";

    private static bool TryAdmitLicensed(Player player, string username)
    {
        FolderSeat.RefreshForLogin();
        var currentMaximum = LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
        if (LicensedPlayerLimit.TryAdmit(player, username))
        {
            return true;
        }

        if (FolderSeat.Status is { IsBlocked: true } seat)
        {
            player.Logger.LogWarning(
                "Login of [{Username}] refused: this HNMO folder has no seat on this computer (id {MachineId}); the licence lets {Allowed} HNMO folder(s) run at once and these already do: {Holders}.",
                username,
                seat.MachineId,
                seat.Allowed,
                string.Join("; ", seat.OtherHolders));
            return false;
        }

        player.Logger.LogWarning(
            "Login of [{Username}] refused: the licensed limit of {Maximum} players at once is reached (license.hnmo raises it).",
            username,
            currentMaximum);
        return false;
    }

    /// <summary>
    /// Refuses the login, because the game server is full. The connection stays at the login screen.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="context">The context of the state change to <see cref="PlayerState.Authenticated"/>, which doesn't happen.</param>
    /// <returns>The result of the session establishment.</returns>
    private static async ValueTask<(bool Success, Account? Account)> RefuseBecauseFullAsync(Player player, StateMachine.StateChangeContext context)
    {
        context.Allowed = false;
        await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
        if (FolderSeat.IsBlocked)
        {
            await SendFolderSeatNoticeAndRefuseAsync(player).ConfigureAwait(false);
            return (false, null);
        }

        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ServerIsFull)).ConfigureAwait(false);
        return (false, null);
    }

    /// <summary>
    /// Refuses a login because another HNMO folder of this computer has the seat, or had it until a moment ago. A client
    /// which doesn't show the notice says "busy, try again later" (<see cref="LoginResult.ConnectionError"/>).
    /// </summary>
    private static async ValueTask SendFolderSeatNoticeAndRefuseAsync(Player player)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            kind = "folderSeat",
            messageEn = "This server can't take players yet: another game server on the same computer is still running or has just stopped. Please try again in about two minutes. If you still see this message then, tell the host.",
            messageVi = "Server này chưa nhận người chơi được: một server game khác trên cùng máy tính vẫn đang chạy hoặc vừa mới tắt. Hãy thử lại sau khoảng hai phút. Nếu lúc đó vẫn thấy thông báo này, hãy báo cho chủ server.",
        });
        await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(payload)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
    }

    private static AsyncLock GetLoginGate(IGameServerContext gameServerContext, string username)
    {
        var serverGates = LoginGates.GetValue(
            gameServerContext,
            static _ => new ConcurrentDictionary<string, AsyncLock>(StringComparer.OrdinalIgnoreCase));
        return serverGates.GetOrAdd(username, static _ => new AsyncLock());
    }

    private static async ValueTask<bool> TryAcquireLoginServerRegistrationAsync(Player player, IGameServerContext gameServerContext, string username)
    {
        using var gate = await GetLoginGate(gameServerContext, username).LockAsync().ConfigureAwait(false);
        if (player.PlayerState.CurrentState.IsDisconnectedOrFinished())
        {
            return false;
        }

        if (await gameServerContext.LoginServer.TryLoginAsync(username, gameServerContext.Id).ConfigureAwait(false))
        {
            // Remembered while the state change is in progress, which a disconnect waits for.
            player.SetLoginServerRegistration(username);
            return true;
        }

        // Safety net: if the login server says the account is logged in on THIS game server,
        // verify under the per-account login gate whether any live player (or active offline player)
        // on this server owns it. If none does, the registration is orphaned and can be safely freed.
        var snapshot = await gameServerContext.LoginServer.GetSnapshotAsync().ConfigureAwait(false);
        if (snapshot is not null
            && snapshot.TryGetValue(username, out var registeredServerId)
            && registeredServerId == gameServerContext.Id
            && !gameServerContext.OfflinePlayerManager.IsActive(username))
        {
            var players = await gameServerContext.GetPlayersAsync().ConfigureAwait(false);
            var hasLiveOwner = players.Any(p =>
                p != player
                && (string.Equals(p.Account?.LoginName, username, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.LoginServerRegistration, username, StringComparison.OrdinalIgnoreCase)));
            if (!hasLiveOwner)
            {
                player.Logger.LogWarning(
                    "Account [{Username}] was marked logged in on server {ServerId}, but no live player owns it. Releasing the stale login registration.",
                    username,
                    gameServerContext.Id);
                await gameServerContext.LoginServer.LogOffAsync(username, gameServerContext.Id).ConfigureAwait(false);
                if (await gameServerContext.LoginServer.TryLoginAsync(username, gameServerContext.Id).ConfigureAwait(false))
                {
                    player.SetLoginServerRegistration(username);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Gets the id of the other game server of this program on which the account is logged in, if any.
    /// </summary>
    private static async ValueTask<byte?> GetOtherHoldingServerAsync(IGameServerContext gameServerContext, string username)
    {
        var snapshot = await gameServerContext.LoginServer.GetSnapshotAsync().ConfigureAwait(false);
        return snapshot is not null
               && snapshot.TryGetValue(username, out var serverId)
               && serverId != gameServerContext.Id
            ? serverId
            : null;
    }

    /// <summary>
    /// Notifies the game servers and external systems, that somebody tried to log into an account which is already logged in.
    /// </summary>
    private static async ValueTask NotifyAlreadyLoggedInAsync(IGameServerContext gameServerContext, string username)
    {
        await gameServerContext.EventPublisher.PlayerAlreadyLoggedInAsync(gameServerContext.Id, username).ConfigureAwait(false);
        await gameServerContext.EventPublisher.GameEventAsync(new AccountLoginBlockedEvent(gameServerContext.Id, DateTime.UtcNow, username)).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops the offline session of the account, and then reserves the account at the login server. The session
    /// saves the character before it logs the account off, so the account is loaded only after that save. When the
    /// session is still saving (e.g. it was stopped at the same time somewhere else), or another login got the
    /// account first, the reservation fails and the login is refused like every second login.
    /// </summary>
    /// <param name="player">The player which logs in.</param>
    /// <param name="gameServerContext">The game server context.</param>
    /// <param name="username">The username.</param>
    /// <returns><c>true</c>, when the player holds the registration of the account now.</returns>
    private async ValueTask<bool> StopOfflineSessionAndReserveAsync(Player player, IGameServerContext gameServerContext, string username)
    {
        if (!await this.WaitForOfflineSessionStopAsync(player, username, () => gameServerContext.OfflinePlayerManager.StopForOwnerAsync(username).AsTask()).ConfigureAwait(false))
        {
            return false;
        }

        return await TryAcquireLoginServerRegistrationAsync(player, gameServerContext, username).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes over the offline session of the account on another game server of this program: that game server stops
    /// the session (it saves the character, then logs the account off), and only then the account is reserved for
    /// the player. A player which is really in the game there isn't touched, so the reservation fails then, like
    /// when the stop takes too long (see <see cref="OfflineSessionStopTimeout"/>), the other game server can't be
    /// reached this way (distributed installation), or another login got the account first.
    /// </summary>
    /// <param name="player">The player which logs in.</param>
    /// <param name="gameServerContext">The game server context of the player.</param>
    /// <param name="username">The username.</param>
    /// <param name="holdingServerId">The id of the game server on which the account is logged in.</param>
    /// <returns><c>true</c>, when the player holds the registration of the account now.</returns>
    private async ValueTask<bool> TryTakeOverOfflineSessionOnOtherServerAsync(Player player, IGameServerContext gameServerContext, string username, byte holdingServerId)
    {
        var stopped = false;
        if (!await this.WaitForOfflineSessionStopAsync(
                player,
                username,
                async () => stopped = await gameServerContext.EventPublisher.StopOfflineSessionAsync(holdingServerId, username).ConfigureAwait(false)).ConfigureAwait(false))
        {
            return false;
        }

        // Tried also when nothing was stopped: the old session may have ended in the meantime. When a player is
        // really in the game, it still holds the account, and the login is refused.
        var reserved = await TryAcquireLoginServerRegistrationAsync(player, gameServerContext, username).ConfigureAwait(false);
        if (stopped)
        {
            player.Logger.LogInformation(
                "Offline session of [{Username}] on game server {HoldingServerId} stopped for a login on game server {ServerId}; account reserved: {Reserved}.",
                username,
                holdingServerId,
                gameServerContext.Id,
                reserved);
        }

        return reserved;
    }

    /// <summary>
    /// Waits for the stop of an offline session, at most <see cref="OfflineSessionStopTimeout"/>.
    /// </summary>
    /// <returns><c>true</c>, when the stop completed in time and without an error.</returns>
    private async ValueTask<bool> WaitForOfflineSessionStopAsync(Player player, string username, Func<Task> stop)
    {
        try
        {
            await stop().WaitAsync(this.OfflineSessionStopTimeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            // The session goes on stopping: it saves and then logs the account off, so the next try of the client gets in.
            player.Logger.LogWarning("Login of [{Username}] refused: its offline session didn't stop within {Timeout}.", username, this.OfflineSessionStopTimeout);
            return false;
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Login of [{Username}] refused: its offline session couldn't be stopped.", username);
            return false;
        }
    }

    private async ValueTask CompleteLoginAsync(Player player, string username, bool success, Account? account)
    {
        if (success && account is { })
        {
            if (player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            {
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                return;
            }

            try
            {
                if (HNMO.Persistence.SharedAccountStore.Current is { } store && !account.IsTemplate && !account.IsBot)
                {
                    // Not earlier: a refused login must not touch the coins of the session which holds the account.
                    await Seasons.SeasonSharedAccounts.TakeSharedCoinsAsync(store, account).ConfigureAwait(false);
                }

                await this.FinishLoginAsync(player, username, account).ConfigureAwait(false);
                RecordLastLogin(player, account.LoginName);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Failed to finish login for [{Username}].", username);
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);

                await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Checks the password. A failure of the database is told apart from a wrong password (<c>BackendError</c>): the
    /// player gets <see cref="LoginResult.ConnectionError"/>, and it isn't counted as a failed login.
    /// </summary>
    private async ValueTask<(AccountState? State, bool BackendError)> AuthenticateAsync(Player player, string username, string password)
    {
        AccountState? state;
        try
        {
            state = await player.PersistenceContext.AuthenticateAsync(username, password).ConfigureAwait(false);
        }
        catch (HNMO.Persistence.AccountLoginCaseConflictException ex)
        {
            player.Logger.LogWarning("Login of [{Username}] refused: duplicate accounts differ only by letter case.", username);
            await SendCaseConflictNoticeAndRefuseAsync(player, ex).ConfigureAwait(false);
            return (null, true);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Login of [{Username}] failed: the password couldn't be checked (not counted as a wrong password).", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            return (null, true);
        }

        if (state is null)
        {
            player.Logger.LogInformation("Account not found or invalid password, username: [{Username}].", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword)).ConfigureAwait(false);
        }

        return (state, false);
    }

    private async ValueTask<bool> RefuseIfModerationBlockedAsync(Player player, string username, string? address, string? deviceId)
    {
        PlugIns.Moderation.BanRecord? active;
        try
        {
            active = this.BanService.FindActiveLoginBlock(username, address, deviceId, DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            if (HNMO.Persistence.SharedAccountStore.Current is not null || HNMO.Interfaces.HnmoSeasonInstance.UsesSeparateSharedDatabase())
            {
                HNMO.Persistence.SharedAccountHealth.RecordOutage(ex);
            }

            player.Logger.LogError(ex, "Couldn't verify shared moderation state for [{Username}]; login refused (fail closed).", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            return true;
        }

        if (active is null)
        {
            var repGuard = this._reputationFeedGuard ?? HubBrain.ReputationFeedGuard.SharedDefault;
            var repAction = repGuard.EvaluateCurrent(deviceId);
            if (repAction == HubBrain.ReputationEnforcementAction.Warn)
            {
                var fpHash = HubBrain.ReputationFeedGuard.HashFingerprint(deviceId);
                repGuard.RecordWarning(username, address, fpHash);
                player.Logger.LogWarning("Reputation feed warning for [{Username}] (fingerprint {FingerprintPrefix}...).", username, fpHash.Length >= 8 ? fpHash[..8] : fpHash);
            }
            else if (repAction == HubBrain.ReputationEnforcementAction.Block)
            {
                var noticeJson = System.Text.Json.JsonSerializer.Serialize(new
                {
                    kind = "Device",
                    reasonEn = "Sign-in refused.",
                    reasonVi = "Đăng nhập bị từ chối.",
                    permanent = true,
                    messageEn = "Sign-in refused. Please contact your server administrator if you believe this is a mistake.",
                    messageVi = "Đăng nhập bị từ chối. Vui lòng liên hệ quản trị viên server nếu bạn cho rằng đây là nhầm lẫn.",
                });
                player.Logger.LogWarning("Login of [{Username}] refused by Anti-Cheat Reputation Feed (auto_block).", username);
                await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(noticeJson)).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountBlocked)).ConfigureAwait(false);
                return true;
            }

            return false;
        }

        await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(BanManagerService.BuildNoticeJson(active))).ConfigureAwait(false);
        var code = active.ExpiresAtUtc.HasValue ? LoginResult.TemporaryBlocked : LoginResult.AccountBlocked;
        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(code)).ConfigureAwait(false);
        return true;
    }

    private async ValueTask<bool> ValidateAccountStateAsync(Player player, AccountState state, string? username = null)
    {
        var now = DateTime.UtcNow;
        if (state == AccountState.Banned)
        {
            // A permanent ban never ends because an older timed ban ran out: only the temporary state below does.
            PlugIns.Moderation.BanRecord? active = null;
            if (username is not null)
            {
                try
                {
                    active = this.BanService.FindActiveLoginBlock(username, null, null, now);
                }
                catch (Exception ex)
                {
                    player.Logger.LogWarning(ex, "Couldn't load detailed ban notice for [{Username}]; refusing login with AccountBlocked.", username);
                }
            }
            if (active is not null)
            {
                await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(BanManagerService.BuildNoticeJson(active))).ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountBlocked)).ConfigureAwait(false);
            return false;
        }

        if (state == AccountState.TemporarilyBanned)
        {
            var active = username is null ? null : this.BanService.FindActiveLoginBlock(username, null, null, now);
            if (active is null && username is not null && this.BanService.HasExpiredAccountBanOnly(username, now))
            {
                if (HNMO.Persistence.SharedAccountStore.Current is { } sharedStore)
                {
                    await sharedStore.SetAccountStateAsync(username, AccountState.Normal).ConfigureAwait(false);
                }

                return true;
            }

            if (active is not null)
            {
                await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(BanManagerService.BuildNoticeJson(active))).ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.TemporaryBlocked)).ConfigureAwait(false);
            return false;
        }

        return true;
    }

    private async ValueTask<(bool Success, Account? Account)> TryEstablishSessionAsync(Player player, string username, bool validateAccountStateAfterLoad)
    {
        // Kept until the state change of the context below is done, see IGameContext.TryReserveLoginPlace.
        IDisposable? reservedPlace = null;
        try
        {
            var previousState = player.PlayerState.CurrentState;
            await using var context = await player.PlayerState.TryBeginAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            if (!context.Allowed)
            {
                if (!player.PlayerState.CurrentState.IsDisconnectedOrFinished())
                {
                    await this.HandleAlreadyConnectedAsync(player, username).ConfigureAwait(false);
                }

                return (false, null);
            }

            // Default to disallowed so any exception or early return never advances a failed login
            // to PlayerState.Authenticated; only set to true once the session is established.
            context.Allowed = false;

            // In-game states also allow transitioning to Authenticated (for LogoutAction), so guard
            // against a duplicate login packet overwriting an active session's registration.
            if (previousState != PlayerState.LoginScreen || player.Account is not null || player.LoginServerRegistration is not null)
            {
                await this.HandleAlreadyConnectedAsync(player, username).ConfigureAwait(false);
                return (false, null);
            }

            if (HostBlockCoordinator.Shared.AreLoginsBlocked)
            {
                var block = HostBlockCoordinator.Shared.ActiveBlock;
                var payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    reasonEn = block?.ReasonEn ?? "This server is shutting down soon.",
                    reasonVi = block?.ReasonVi ?? "Server sắp dừng hoạt động.",
                });
                await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(payload)).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.TemporaryBlocked)).ConfigureAwait(false);
                return (false, null);
            }

            if (player.GameContext is not IGameServerContext gameServerContext)
            {
                return (false, null);
            }

            if (player.GameContext.OfflinePlayerManager.TryGetPlayer(username, out var offlinePlayer))
            {
                // The player takes over the place of its offline player. It needs a free place only when the
                // offline player isn't logged in anymore, e.g. because its session ended in the meantime.
                // The place is reserved before the offline session gets stopped, so it's kept when it fails.
                reservedPlace = TryReservePlace(player, gameServerContext, username, offlinePlayer);
                if (reservedPlace is null)
                {
                    return await RefuseBecauseFullAsync(player, context).ConfigureAwait(false);
                }

                var isTemplateOffline = offlinePlayer!.IsTemplatePlayer;

                // A running offline session keeps its account logged in at the login server (see OfflinePlayerManager),
                // so no login on another game server can load the character while the session plays it. Here, the
                // session is stopped first: it saves and only then logs the account off, and the account is reserved
                // after that, see StopOfflineSessionAndReserveAsync.
                var heldByOfflineSession = !isTemplateOffline
                    && string.Equals(offlinePlayer.LoginServerRegistration, username, StringComparison.OrdinalIgnoreCase);
                if (!isTemplateOffline && !heldByOfflineSession)
                {
                    if (!await TryAcquireLoginServerRegistrationAsync(player, gameServerContext, username).ConfigureAwait(false))
                    {
                        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected)).ConfigureAwait(false);
                        await NotifyAlreadyLoggedInAsync(gameServerContext, username).ConfigureAwait(false);
                        return (false, null);
                    }

                    if (offlinePlayer.Account is not { IsBot: true } && !TryAcquireSharedSeasonClaim(player, username))
                    {
                        await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected)).ConfigureAwait(false);
                        await NotifyAlreadyLoggedInAsync(gameServerContext, username).ConfigureAwait(false);
                        return (false, null);
                    }
                }

                // Checked before the offline session is stopped, so that it keeps running when the account is rejected.
                if (offlinePlayer.Account is { } runningAccount
                    && !await this.CheckJoinRequirementsAsync(player, runningAccount, gameServerContext).ConfigureAwait(false))
                {
                    await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                    return (false, null);
                }

                // The folder's licensed player limit, before the offline session is stopped (see LicensedPlayerLimit).
                if (!TryAdmitLicensed(player, isTemplateOffline ? TemplatePlace(username) : username))
                {
                    return await RefuseBecauseFullAsync(player, context).ConfigureAwait(false);
                }

                if (heldByOfflineSession
                    && !await this.StopOfflineSessionAndReserveAsync(player, gameServerContext, username).ConfigureAwait(false))
                {
                    await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected)).ConfigureAwait(false);
                    await NotifyAlreadyLoggedInAsync(gameServerContext, username).ConfigureAwait(false);
                    return (false, null);
                }

                if (heldByOfflineSession && offlinePlayer.Account is not { IsBot: true } && !TryAcquireSharedSeasonClaim(player, username))
                {
                    await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                    await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected)).ConfigureAwait(false);
                    await NotifyAlreadyLoggedInAsync(gameServerContext, username).ConfigureAwait(false);
                    return (false, null);
                }

                var offlineAccount = await this.HandleOfflineSessionHandoverAsync(player, username).ConfigureAwait(false);
                if (offlineAccount is null)
                {
                    await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                    return (false, null);
                }

                context.Allowed = true;
                return (true, offlineAccount);
            }

            // The account is reserved at the login server BEFORE it's loaded. The old session of an
            // account saves its progress and only then logs off (see Player.DisconnectAsync), so a
            // reservation which succeeds guarantees that the load below sees that save. Loading first
            // let a quick reconnect (the client resumes about 2 seconds after a lost connection) load
            // the account while the old session was still saving, and reserve it right after the old
            // session logged off: two diverging copies of the character, and the database ended up
            // with both of them - duplicated items, and items on top of each other.
            var reserved = await TryAcquireLoginServerRegistrationAsync(player, gameServerContext, username).ConfigureAwait(false);
            if (!reserved && await GetOtherHoldingServerAsync(gameServerContext, username).ConfigureAwait(false) is { } holdingServerId)
            {
                // Logged in on another game server of this program: when an offline session holds it there, the login
                // takes it over, the same way as on the game server of the session (see above). The place is reserved
                // first, so that a full game server doesn't stop the session.
                reservedPlace = TryReservePlace(player, gameServerContext, username, null);
                if (reservedPlace is null)
                {
                    return await RefuseBecauseFullAsync(player, context).ConfigureAwait(false);
                }

                reserved = await this.TryTakeOverOfflineSessionOnOtherServerAsync(player, gameServerContext, username, holdingServerId).ConfigureAwait(false);
            }

            if (reserved)
            {
                // A full game server refuses the login before the account gets loaded. When the account
                // couldn't be reserved, it's loaded first, so that an account which is logged in
                // somewhere else is still reported as such (unless it's a template account).
                reservedPlace ??= TryReservePlace(player, gameServerContext, username, null);
                if (reservedPlace is null)
                {
                    return await RefuseBecauseFullAsync(player, context).ConfigureAwait(false);
                }
            }

            var seasonClaimed = reserved && TryAcquireSharedSeasonClaim(player, username);

            Account? loadedAccount;
            try
            {
                loadedAccount = await player.PersistenceContext.GetAccountByLoginNameAsync(username).ConfigureAwait(false);
            }
            catch (HNMO.Persistence.AccountLoginCaseConflictException ex)
            {
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                player.Logger.LogWarning("Login of [{Username}] refused while loading account: duplicate accounts differ only by letter case.", username);
                await SendCaseConflictNoticeAndRefuseAsync(player, ex).ConfigureAwait(false);
                return (false, null);
            }

            if (loadedAccount is null)
            {
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                player.Logger.LogError("Failed to load account {Username} after authentication.", username);
                await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
                return (false, null);
            }

            if (!await this.CheckJoinRequirementsAsync(player, loadedAccount, gameServerContext).ConfigureAwait(false))
            {
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                return (false, null);
            }

            if (validateAccountStateAfterLoad
                && !await this.ValidateAccountStateAsync(player, loadedAccount.State, loadedAccount.LoginName).ConfigureAwait(false))
            {
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                context.Allowed = false;
                return (false, null);
            }

            if (loadedAccount.IsTemplate)
            {
                // Template accounts may be logged in several times at once, so they never hold the reservation.
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
            }

            if (loadedAccount.IsBot)
            {
                SeasonLoginTracker.Current.Release(player.ReleaseSharedSeasonClaim(), player.Logger);
            }

            var allowedBySeason = seasonClaimed || loadedAccount.IsTemplate || loadedAccount.IsBot;
            if ((!reserved && !loadedAccount.IsTemplate) || !allowedBySeason)
            {
                await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected)).ConfigureAwait(false);
                await NotifyAlreadyLoggedInAsync(gameServerContext, username).ConfigureAwait(false);
                return (false, null);
            }

            reservedPlace ??= TryReservePlace(player, gameServerContext, username, null);
            if (reservedPlace is null)
            {
                return await RefuseBecauseFullAsync(player, context).ConfigureAwait(false);
            }

            // The folder's licensed player limit (see LicensedPlayerLimit); whoever logs in from a client counts.
            if (!TryAdmitLicensed(player, loadedAccount.IsTemplate ? TemplatePlace(username) : username))
            {
                return await RefuseBecauseFullAsync(player, context).ConfigureAwait(false);
            }

            context.Allowed = true;
            return (true, loadedAccount);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Unexpected error during login through login server.");
            await ReleaseLoginServerRegistrationAsync(player).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            return (false, null);
        }
        finally
        {
            // After the state change: the context is disposed when the try block is left.
            reservedPlace?.Dispose();
        }
    }

    private static async ValueTask<bool> RefuseIfMaintenanceModeAsync(Player player, string username)
    {
        if (!PlugIns.HostWindowRuntimeState.IsMaintenanceModeActive())
        {
            return false;
        }

        player.Logger.LogWarning("Login of [{Username}] refused: server is in maintenance mode.", username);
        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ServerIsFull)).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Checks if the account fulfills the <see cref="IGameServerContext.JoinRequirements"/> of the game server,
    /// and shows the login result to the player if it doesn't.
    /// </summary>
    /// <remarks>
    /// Game masters can join every game server, so that they can look after the players.
    /// </remarks>
    /// <returns><c>true</c>, if the account may join the game server.</returns>
    private async ValueTask<bool> CheckJoinRequirementsAsync(Player player, Account account, IGameServerContext gameServerContext)
    {
        if (account.State is AccountState.GameMaster or AccountState.GameMasterInvisible)
        {
            return true;
        }

        if (account.GetFirstUnfulfilledRequirement(gameServerContext.JoinRequirements, DateTime.UtcNow) is not { } requirement)
        {
            return true;
        }

        player.Logger.LogInformation("Account {Username} doesn't fulfill the join requirement [{Requirement}] of game server {ServerId}.", account.LoginName, requirement, gameServerContext.Id);

        // When the account has an expired grant of the attribute, its subscription is over.
        // Without any grant of the attribute, the account never had a subscription.
        var result = account.AttributeGrants?.Any(grant => grant.Attribute == requirement.Attribute) is true
            ? LoginResult.SubscriptionTermOver
            : LoginResult.NoChargeInfo;
        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(result)).ConfigureAwait(false);
        return false;
    }

    private async ValueTask<Account?> HandleOfflineSessionHandoverAsync(Player player, string username)
    {
        player.Logger.LogInformation("Account {Username} has an active offline session. Stopping it and reloading account data.", username);

        try
        {
            await player.GameContext.OfflinePlayerManager.StopForOwnerAsync(username).ConfigureAwait(false);
            var account = await player.PersistenceContext.GetAccountByLoginNameAsync(username).ConfigureAwait(false);
            if (account is null)
            {
                player.Logger.LogError("Failed to reload account {Username} after stopping offline session.", username);
                await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            }

            return account;
        }
        catch (HNMO.Persistence.AccountLoginCaseConflictException ex)
        {
            player.Logger.LogWarning("Offline handover login of [{Username}] refused: duplicate accounts differ only by letter case.", username);
            await SendCaseConflictNoticeAndRefuseAsync(player, ex).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Failed to reload account {Username} after stopping offline session.", username);
            await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
            return null;
        }
    }

    private static async ValueTask SendCaseConflictNoticeAndRefuseAsync(Player player, HNMO.Persistence.AccountLoginCaseConflictException ex)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            kind = "caseConflict",
            messageEn = ex.MessageEn,
            messageVi = ex.MessageVi,
        });
        await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(v => v.SendBanNoticeAsync(payload)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.ConnectionError)).ConfigureAwait(false);
    }

    private async ValueTask HandleAlreadyConnectedAsync(Player player, string username)
    {
        var result = player.LoginResultOverride ?? LoginResult.AccountAlreadyConnected;
        player.LoginResultOverride = null;
        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(result)).ConfigureAwait(false);
        if (player.GameContext is IGameServerContext gameServerContext)
        {
            await NotifyAlreadyLoggedInAsync(gameServerContext, username).ConfigureAwait(false);
        }
    }

    private async ValueTask FinishLoginAsync(Player player, string username, Account account)
    {
        await player.SetAccountAsync(account).ConfigureAwait(false);
        player.Logger.LogDebug("Login successful, username: [{Username}].", username);
        if (!account.IsBot && !account.IsTemplate && !player.IsTemplatePlayer)
        {
            HubStatistics.NoteLogin();
        }

        if (player.IsTemplatePlayer)
        {
            foreach (var character in account.Characters)
            {
                var counter = Interlocked.Increment(ref _templateCounter);
                character.Name = $"_{counter}";
            }
        }

        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(p => p.ShowLoginResultAsync(LoginResult.Ok)).ConfigureAwait(false);
    }
}