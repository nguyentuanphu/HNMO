// <copyright file="LoginAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Lets a player log in with a password or a ticket.</summary>
public class LoginAction
{
    /// <summary>How often a login waits for the same account to leave.</summary>
    private const int MaximumWaits = 50;

    private static readonly TimeSpan WaitTime = TimeSpan.FromMilliseconds(200);

    /// <summary>How long a login waits for another server which ends the offline player of the account.</summary>
    private static readonly TimeSpan OfflineSessionStopTimeout = TimeSpan.FromSeconds(10);

    private static int _templates;

    /// <summary>Logs a player in with a password.</summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The login name.</param>
    /// <param name="password">The password.</param>
    /// <returns>The task.</returns>
    public ValueTask LoginAsync(Player player, string username, string password)
        => LogInAsync(
            player,
            username,
            () => player.PersistenceContext.GetAccountByLoginNameAsync(username, password),
            shared => ValueTask.FromResult(VerifyPassword(password, shared.PasswordHash)));

    /// <summary>Logs a player in with a ticket of the website or the launcher.</summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The login name.</param>
    /// <param name="ticket">The ticket.</param>
    /// <param name="ticketStore">Where the tickets are, if it's not the store of this process.</param>
    /// <returns>The task.</returns>
    public ValueTask LoginWithTicketAsync(Player player, string username, string ticket, WebLoginTicketStore? ticketStore = null)
        => LogInAsync(
            player,
            username,
            async () => (ticketStore ?? WebLoginTicketStore.Shared).TryRedeem(username, ticket)
                ? await player.PersistenceContext.GetAccountByLoginNameAsync(username).ConfigureAwait(false)
                : null,
            _ => ValueTask.FromResult((ticketStore ?? WebLoginTicketStore.Shared).TryRedeem(username, ticket)));

    /// <remarks>Unconfirmed: a player who isn't at the login screen gets no answer, and an error of the database counts as a problem of the connection.</remarks>
    private static async ValueTask LogInAsync(
        Player player,
        string loginName,
        Func<ValueTask<Account?>> findAccount,
        Func<SharedAccount, ValueTask<bool>> verifyShared)
    {
        if (player.PlayerState.CurrentState != PlayerState.LoginScreen)
        {
            return;
        }

        LoginResult result;
        try
        {
            result = await player.RunPersistenceExclusiveAsync(() => TryLogInAsync(player, loginName, findAccount, verifyShared)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The client waits for an answer.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "A login failed.");
            result = LoginResult.ConnectionError;
        }

        await player.InvokeViewPlugInAsync<IShowLoginResultPlugIn>(x => x.ShowLoginResultAsync(result)).ConfigureAwait(false);
    }

    private static async ValueTask<LoginResult> TryLogInAsync(
        Player player,
        string loginName,
        Func<ValueTask<Account?>> findAccount,
        Func<SharedAccount, ValueTask<bool>> verifyShared)
    {
        var rules = player.GameContext.LoginRules;
        if (rules.IsLocked(player, loginName))
        {
            return LoginResult.ConnectionClosed3Fails;
        }

        if (await rules.RefuseAsync(player, loginName).ConfigureAwait(false) is { } refusal)
        {
            return refusal;
        }

        if (SharedAccountStore.Current is { IsAuthoritativeForLogin: true } sharedStore)
        {
            return await TryLogInWithSharedStoreAsync(player, sharedStore, loginName, rules, verifyShared).ConfigureAwait(false);
        }

        var account = await findAccount().ConfigureAwait(false);
        rules.RecordAttempt(player, loginName, account is not null);
        if (account is null)
        {
            return LoginResult.InvalidPassword;
        }

        if (await BlockChecks.RefuseLoginAsync(player, account).ConfigureAwait(false) is { } blocked)
        {
            return blocked;
        }

        if (await CheckPendingSaveSettlementAsync(player, account.LoginName, account.LanguageIsoCode, SharedAccountStore.Current).ConfigureAwait(false) is { } pending)
        {
            return pending;
        }

        // It comes before the check for a free place, because the offline player has one. The requirements are only checked afterwards.
        var wasOffline = !account.IsTemplate && player.GameContext.OfflinePlayerManager.IsActive(account.LoginName);
        if (wasOffline)
        {
            await player.GameContext.OfflinePlayerManager.StopAsync(account.LoginName).ConfigureAwait(false);
        }

        if (player.GameContext is not IGameServerContext context)
        {
            return await EstablishAsync(player, account, wasOffline, sharedStore: null).ConfigureAwait(false);
        }

        if (!context.TryReserveLoginPlace())
        {
            return LoginResult.ServerIsFull;
        }

        try
        {
            return await EstablishAsync(player, account, wasOffline, sharedStore: null).ConfigureAwait(false);
        }
        finally
        {
            context.ReleaseLoginPlace();
        }
    }

    private static async ValueTask<LoginResult> TryLogInWithSharedStoreAsync(
        Player player,
        ISharedAccountStore sharedStore,
        string loginName,
        ILoginRules rules,
        Func<SharedAccount, ValueTask<bool>> verifyShared)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            rules.RecordAttempt(player, loginName, false);
            return LoginResult.InvalidPassword;
        }

        SharedAccount? shared;
        try
        {
            shared = await sharedStore.FindAsync(loginName).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Fail closed when the shared account store is unreachable or throws.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "Shared account lookup failed during login for {LoginName}.", loginName);
            return LoginResult.ConnectionError;
        }

        if (shared is null)
        {
            rules.RecordAttempt(player, loginName, false);
            return LoginResult.InvalidPassword;
        }

        // Authenticate against the shared account before mutating any local row or baseline.
        var isVerified = await verifyShared(shared).ConfigureAwait(false);
        rules.RecordAttempt(player, loginName, isVerified);
        if (!isVerified)
        {
            return LoginResult.InvalidPassword;
        }

        var probe = new Persistence.BasicModel.Account
        {
            LoginName = shared.LoginName,
            State = shared.State,
            LanguageIsoCode = string.IsNullOrWhiteSpace(shared.LanguageIsoCode) ? "en" : shared.LanguageIsoCode,
        };
        if (await BlockChecks.RefuseLoginAsync(player, probe).ConfigureAwait(false) is { } blocked)
        {
            return blocked;
        }

        if (await CheckPendingSaveSettlementAsync(player, shared.LoginName, shared.LanguageIsoCode, sharedStore).ConfigureAwait(false) is { } pending)
        {
            return pending;
        }

        var wasOffline = player.GameContext.OfflinePlayerManager.IsActive(shared.LoginName);
        if (wasOffline)
        {
            await player.GameContext.OfflinePlayerManager.StopAsync(shared.LoginName).ConfigureAwait(false);
        }

        if (player.GameContext is not IGameServerContext context)
        {
            var (mirrored, failed) = await SeasonSharedAccounts.MirrorAccountOnLoginAsync(player, sharedStore, shared.LoginName).ConfigureAwait(false);
            if (failed)
            {
                return LoginResult.ConnectionError;
            }

            if (mirrored is null)
            {
                return LoginResult.InvalidPassword;
            }

            var account = await player.PersistenceContext.GetAccountByLoginNameAsync(mirrored.LoginName).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The account isn't stored any more.");
            if (await BlockChecks.RefuseLoginAsync(player, account).ConfigureAwait(false) is { } localBlocked)
            {
                return localBlocked;
            }

            return await CompleteAsync(player, account, mirroredCoins: mirrored.Coins).ConfigureAwait(false) ? LoginResult.Ok : LoginResult.ConnectionError;
        }

        if (!context.TryReserveLoginPlace())
        {
            return LoginResult.ServerIsFull;
        }

        try
        {
            return await EstablishAsync(player, probe, wasOffline, sharedStore).ConfigureAwait(false);
        }
        finally
        {
            context.ReleaseLoginPlace();
        }
    }

    /// <summary>Logs the player in.</summary>
    /// <param name="player">The player.</param>
    /// <param name="account">The account, as it was loaded for the checks.</param>
    /// <param name="isOutdated">Whether somebody else has saved the account since then.</param>
    /// <param name="sharedStore">Authoritative shared account store to mirror from after session establishment, if enabled.</param>
    private static async ValueTask<LoginResult> EstablishAsync(Player player, Account account, bool isOutdated, ISharedAccountStore? sharedStore)
    {
        if (account.IsTemplate)
        {
            return JoinRequirementCheck.Refuse(player, account) is { } reason ? reason
                : await CompleteAsync(player, MakeCopy(player, account), mirroredCoins: null).ConfigureAwait(false) ? LoginResult.Ok : LoginResult.ConnectionError;
        }

        if (player.GameContext is not IGameServerContext { LoginServer: { } logins } server)
        {
            return await CompleteAsync(player, isOutdated ? await ReloadAsync(player, account).ConfigureAwait(false) : account, mirroredCoins: null).ConfigureAwait(false) ? LoginResult.Ok : LoginResult.ConnectionError;
        }

        if (await TryEstablishSessionAsync(player, account, server).ConfigureAwait(false) is null)
        {
            return LoginResult.AccountAlreadyConnected;
        }

        var crossSeasonRealm = sharedStore is not null && !player.GameContext.LoginRules.AllowSameAccountAcrossSeasons
            ? ActiveCrossSeasonSession.ResolveOwnerSeason()
            : null;
        if (crossSeasonRealm is not null)
        {
            var crossResult = await sharedStore!.TryAcquireCrossSeasonSessionAsync(
                account.LoginName,
                crossSeasonRealm,
                server.Id,
                player.GameContext.Clock.UtcNow).ConfigureAwait(false);
            if (!crossResult.Acquired)
            {
                await logins.LogOffAsync(account.LoginName, server.Id).ConfigureAwait(false);
                var otherSeason = crossResult.ExistingSession?.Season ?? "?";
                var text = FormatLoginMessage(nameof(PlayerMessage.AccountActiveInOtherSeason), account.LanguageIsoCode, otherSeason);
                await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)).ConfigureAwait(false);
                return LoginResult.AccountAlreadyConnected;
            }
        }

        // The account is free again after the last save. The player can also have gone before it was logged in.
        // It's told only once, because the account can belong to the next player by then.
        var isLoggedOff = 0;
        var isLicenseReleased = 0;
        var loginName = account.LoginName;
        var places = player.GameContext.LicensedPlaces;
        CancellationTokenSource? heartbeatCts = null;
        Task? heartbeatTask = null;
        if (crossSeasonRealm is not null)
        {
            (heartbeatCts, heartbeatTask) = StartCrossSeasonHeartbeat(sharedStore!, loginName, crossSeasonRealm, server.Id, player.GameContext.Clock, player.Logger);
        }

        async ValueTask LogOffAsync()
        {
            if (Interlocked.Exchange(ref isLoggedOff, 1) != 0)
            {
                return;
            }

            if (heartbeatCts is not null)
            {
                await heartbeatCts.CancelAsync().ConfigureAwait(false);
                if (heartbeatTask is not null)
                {
                    try
                    {
#pragma warning disable VSTHRD003 // Heartbeat runs on Task.Run without a captured context and was cancelled above.
                        await heartbeatTask.ConfigureAwait(false);
#pragma warning restore VSTHRD003
                    }
#pragma warning disable CA1031 // Heartbeat task already logs its own failures; logoff must finish cleanly.
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        player.Logger.LogWarning(ex, "Cross-season heartbeat task faulted during logoff for {LoginName} in {Realm}.", loginName, crossSeasonRealm);
                    }
                }

                heartbeatCts.Dispose();
            }

            if (crossSeasonRealm is not null)
            {
                try
                {
                    await sharedStore!.ReleaseCrossSeasonSessionAsync(loginName, crossSeasonRealm, server.Id).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Best-effort release must not block local session cleanup.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    player.Logger.LogWarning(ex, "Could not release cross-season session for {LoginName} in {Realm}.", loginName, crossSeasonRealm);
                }
            }

            await logins.LogOffAsync(loginName, server.Id).ConfigureAwait(false);
        }

        void ReleaseLicense()
        {
            if (Interlocked.Exchange(ref isLicenseReleased, 1) == 0)
            {
                places.Release(player);
            }
        }

        try
        {
            player.PlayerDisconnected += _ =>
            {
                if (!player.IsHandingOffToOffline)
                {
                    ReleaseLicense();
                }

                return LogOffAsync();
            };
            CoinBalances? mirroredCoins = null;
            if (sharedStore is not null)
            {
                // Re-read and mirror after session establishment and any offline-session stop/flush so post-stop balances win.
                var (freshShared, failed) = await SeasonSharedAccounts.MirrorAccountOnLoginAsync(player, sharedStore, loginName).ConfigureAwait(false);
                if (failed)
                {
                    ReleaseLicense();
                    await LogOffAsync().ConfigureAwait(false);
                    return LoginResult.ConnectionError;
                }

                if (freshShared is null)
                {
                    ReleaseLicense();
                    await LogOffAsync().ConfigureAwait(false);
                    return LoginResult.InvalidPassword;
                }

                mirroredCoins = freshShared.Coins;
            }

            account = await ReloadAsync(player, account).ConfigureAwait(false);
            if (await BlockChecks.RefuseLoginAsync(player, account).ConfigureAwait(false) is { } blocked)
            {
                ReleaseLicense();
                await LogOffAsync().ConfigureAwait(false);
                return blocked;
            }

            if (JoinRequirementCheck.Refuse(player, account) is { } reason)
            {
                ReleaseLicense();
                await LogOffAsync().ConfigureAwait(false);
                return reason;
            }

            if (mirroredCoins is { } coins)
            {
                SharedCoinCoordinator.SetBaseline(account, coins);
                player.MarkCoinBaselineKnown(account);
            }

            player.Account = account;
            if (!places.TryAcquire(player, maxLicensedPlaces: null))
            {
                ReleaseLicense();
                player.Account = null;
                await LogOffAsync().ConfigureAwait(false);
                return LoginResult.ServerIsFull;
            }

            if (await CompleteAsync(player, account, clearAccountOnFailure: false, mirroredCoins: mirroredCoins).ConfigureAwait(false))
            {
                return LoginResult.Ok;
            }
        }
        catch
        {
            ReleaseLicense();
            player.Account = null;
            await LogOffAsync().ConfigureAwait(false);
            throw;
        }

        ReleaseLicense();
        player.Account = null;
        await LogOffAsync().ConfigureAwait(false);
        return LoginResult.ConnectionError;
    }

    /// <summary>
    /// Takes the account at the login server. If a player of the same account is just leaving this server, it waits up to 10 seconds
    /// until that one is saved. An offline player on another server is ended.
    /// </summary>
    /// <returns><c>null</c> if the account isn't free; <c>true</c> if somebody else had it until now.</returns>
    /// <remarks>Unconfirmed: a player who is still there keeps the account.</remarks>
    private static async ValueTask<bool?> TryEstablishSessionAsync(Player player, Account account, IGameServerContext server)
    {
        var (wasLeaving, wasStopped) = (false, false);
        for (var i = 0; !await server.LoginServer.TryLoginAsync(account.LoginName, server.Id).ConfigureAwait(false); i++)
        {
            // The other one isn't among the players any more for a moment before its account is free.
            wasLeaving |= (await server.GetPlayersAsync().ConfigureAwait(false))
                .Any(x => x.PlayerState.CurrentState.IsDisconnectedOrFinished() && string.Equals(x.Account?.LoginName, account.LoginName, StringComparison.OrdinalIgnoreCase));
            if (!wasLeaving && !wasStopped && await StopElsewhereAsync(player, account, server).ConfigureAwait(false))
            {
                wasStopped = true;
                continue;
            }

            if (i == MaximumWaits || !wasLeaving || player.PlayerState.CurrentState != PlayerState.LoginScreen)
            {
                return null;
            }

            await server.Clock.Delay(WaitTime).ConfigureAwait(false);
        }

        return wasLeaving || wasStopped;
    }

    /// <summary>Asks the other servers to end the offline player of an account.</summary>
    private static async ValueTask<bool> StopElsewhereAsync(Player player, Account account, IGameServerContext server)
    {
        var isStopped = false;
        var stop = player.RunLoggedAsync(async () => isStopped = await server.EventPublisher.StopOfflineSessionAsync(server.Id, account.LoginName).ConfigureAwait(false));
        if (!stop.IsCompleted)
        {
            using var end = new CancellationTokenSource();
            await Task.WhenAny(stop, server.Clock.Delay(OfflineSessionStopTimeout, end.Token)).ConfigureAwait(false);
            await end.CancelAsync().ConfigureAwait(false);
        }

        return stop.IsCompleted && isStopped;
    }

    /// <summary>Loads an account again after somebody else has saved it. Otherwise what happened since then would be lost, or items would exist twice.</summary>
    private static async ValueTask<Account> ReloadAsync(Player player, Account account)
    {
        player.RenewPersistenceContext();
        return await player.PersistenceContext.GetAccountByLoginNameAsync(account.LoginName).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The account isn't stored any more.");
    }

    /// <summary>Makes an account of its own for each player of a template. It's never saved.</summary>
    /// <remarks>Unconfirmed: the number follows the name of each character.</remarks>
    private static Account MakeCopy(Player player, Account template)
    {
        var result = StoredCopy.Create(template);
        foreach (var character in result.Characters)
        {
            character.Name += $"_{Interlocked.Increment(ref _templates)}";
        }

        player.IsTemplatePlayer = true;
        return result;
    }

    private static bool VerifyPassword(string password, string? passwordHash)
    {
        if (string.IsNullOrEmpty(passwordHash))
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify(password, passwordHash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }

    private static (CancellationTokenSource Cts, Task Task) StartCrossSeasonHeartbeat(
        ISharedAccountStore sharedStore,
        string loginName,
        string season,
        int serverId,
        IClock clock,
        ILogger logger)
    {
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        var task = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(ActiveCrossSeasonSession.HeartbeatInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    try
                    {
                        await sharedStore.RenewCrossSeasonSessionAsync(loginName, season, serverId, clock.UtcNow, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        break;
                    }
#pragma warning disable CA1031 // Best-effort heartbeat renewal keeps running across transient errors.
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        logger.LogWarning(ex, "Could not renew cross-season session heartbeat for {LoginName} in {Realm}.", loginName, season);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        });
        return (cts, task);
    }

    private static async ValueTask<LoginResult?> CheckPendingSaveSettlementAsync(Player player, string loginName, string? languageIsoCode, ISharedAccountStore? sharedStore)
    {
        var nowUtc = player.GameContext.Clock.UtcNow;
        var hasLocalWait = PendingCoinSaveGuard.TryGetRemainingWait(loginName, nowUtc, out var remaining);
        if (sharedStore is not null)
        {
            bool hasOpenPrepared;
            try
            {
                hasOpenPrepared = await sharedStore.HasPendingPreparedTransactionAsync(loginName).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Fail closed when the shared database cannot be checked for unsettled transactions.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                player.Logger.LogError(ex, "Could not check unsettled shared-coin transactions during login for {LoginName}.", loginName);
                return LoginResult.ConnectionError;
            }

            if (hasOpenPrepared)
            {
                var openRemaining = remaining;
                if (!hasLocalWait)
                {
                    DateTime? oldestCreatedUtc = null;
                    try
                    {
                        oldestCreatedUtc = await sharedStore.GetOldestPendingPreparedTransactionUtcAsync(loginName).ConfigureAwait(false);
                    }
#pragma warning disable CA1031 // Fall back to the configured wait duration when timestamp lookup fails.
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        player.Logger.LogWarning(ex, "Could not read oldest unsettled transaction timestamp for {LoginName}.", loginName);
                    }

                    openRemaining = oldestCreatedUtc is { } created
                        ? (created.ToUniversalTime() + PendingCoinSaveGuard.WaitDuration) - nowUtc.ToUniversalTime()
                        : PendingCoinSaveGuard.WaitDuration;
                }

                var waitSeconds = Math.Max(1, (int)Math.Ceiling(openRemaining.TotalSeconds));
                var pendingText = FormatLoginMessage(nameof(PlayerMessage.AccountPendingSaveSettlement), languageIsoCode, waitSeconds);
                await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(pendingText, MessageType.BlueNormal)).ConfigureAwait(false);
                return LoginResult.TemporaryBlocked;
            }
        }

        if (!hasLocalWait)
        {
            return null;
        }

        var seconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
        var text = FormatLoginMessage(nameof(PlayerMessage.AccountPendingSaveSettlement), languageIsoCode, seconds);
        await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)).ConfigureAwait(false);
        return LoginResult.TemporaryBlocked;
    }

    private static string FormatLoginMessage(string key, string? languageIsoCode, params object[] args)
    {
        var culture = !string.IsNullOrWhiteSpace(languageIsoCode) && languageIsoCode.StartsWith("vi", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("vi")
            : CultureInfo.InvariantCulture;
        var template = PlayerMessage.ResourceManager.GetString(key, culture)
            ?? PlayerMessage.ResourceManager.GetString(key, CultureInfo.InvariantCulture)
            ?? key;
        return args.Length > 0 ? string.Format(culture, template, args) : template;
    }

    private static async ValueTask<bool> CompleteAsync(Player player, Account account, bool clearAccountOnFailure = true, CoinBalances? mirroredCoins = null)
    {
        if (mirroredCoins is { } coins)
        {
            SharedCoinCoordinator.SetBaseline(account, coins);
            player.MarkCoinBaselineKnown(account);
        }

        player.Account = account;
        if (await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false))
        {
            return true;
        }

        if (clearAccountOnFailure)
        {
            player.Account = null;
        }

        return false;
    }
}
