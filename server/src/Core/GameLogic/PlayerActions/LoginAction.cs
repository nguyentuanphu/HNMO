// <copyright file="LoginAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Login;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Lets a player log in with a password or a ticket.</summary>
public class LoginAction
{
    /// <summary>How often a login waits for the same account to leave.</summary>
    private const int MaximumWaits = 50;

    private static readonly TimeSpan WaitTime = TimeSpan.FromMilliseconds(200);

    private static int _templates;

    /// <summary>Logs a player in with a password.</summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The login name.</param>
    /// <param name="password">The password.</param>
    /// <returns>The task.</returns>
    public ValueTask LoginAsync(Player player, string username, string password)
        => LogInAsync(player, username, () => player.PersistenceContext.GetAccountByLoginNameAsync(username, password));

    /// <summary>Logs a player in with a ticket of the website or the launcher.</summary>
    /// <param name="player">The player.</param>
    /// <param name="username">The login name.</param>
    /// <param name="ticket">The ticket.</param>
    /// <param name="ticketStore">Where the tickets are, if it's not the store of this process.</param>
    /// <returns>The task.</returns>
    public ValueTask LoginWithTicketAsync(Player player, string username, string ticket, WebLoginTicketStore? ticketStore = null)
        => LogInAsync(player, username, async () => (ticketStore ?? WebLoginTicketStore.Shared).TryRedeem(username, ticket)
            ? await player.PersistenceContext.GetAccountByLoginNameAsync(username).ConfigureAwait(false)
            : null);

    /// <remarks>Unconfirmed: a player who isn't at the login screen gets no answer, and an error of the database counts as a problem of the connection.</remarks>
    private static async ValueTask LogInAsync(Player player, string loginName, Func<ValueTask<Account?>> findAccount)
    {
        if (player.PlayerState.CurrentState != PlayerState.LoginScreen)
        {
            return;
        }

        LoginResult result;
        try
        {
            result = await player.RunPersistenceExclusiveAsync(() => TryLogInAsync(player, loginName, findAccount)).ConfigureAwait(false);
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

    private static async ValueTask<LoginResult> TryLogInAsync(Player player, string loginName, Func<ValueTask<Account?>> findAccount)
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

        var account = await findAccount().ConfigureAwait(false);
        rules.RecordAttempt(player, loginName, account is not null);
        switch (account?.State)
        {
            case null:
                return LoginResult.InvalidPassword;
            case AccountState.Banned:
                return LoginResult.AccountBlocked;
            case AccountState.TemporarilyBanned:
                return LoginResult.TemporaryBlocked;
        }

        if (await player.GameContext.AccountBlocks.GetAsync(account!.LoginName, player.GameContext.Clock.UtcNow).ConfigureAwait(false) is { } block)
        {
            // Missing: the notice with the reason, because its content isn't specified yet.
            return block.End is null ? LoginResult.AccountBlocked : LoginResult.TemporaryBlocked;
        }

        // Unconfirmed: a template needs the attributes and a place, too, and a game master needs a place.
        if (player.GameContext is not IGameServerContext context)
        {
            return await EstablishAsync(player, account).ConfigureAwait(false);
        }

        if (!context.TryReserveLoginPlace())
        {
            return LoginResult.ServerIsFull;
        }

        try
        {
            return await EstablishAsync(player, account).ConfigureAwait(false);
        }
        finally
        {
            context.ReleaseLoginPlace();
        }
    }

    private static async ValueTask<LoginResult> EstablishAsync(Player player, Account account)
    {
        if (account.IsTemplate)
        {
            return JoinRequirementCheck.Refuse(player, account) is { } reason ? reason
                : await CompleteAsync(player, MakeCopy(player, account)).ConfigureAwait(false) ? LoginResult.Ok : LoginResult.ConnectionError;
        }

        if (player.GameContext is not IGameServerContext { LoginServer: { } logins } server)
        {
            return await CompleteAsync(player, account).ConfigureAwait(false) ? LoginResult.Ok : LoginResult.ConnectionError;
        }

        if (!await TryEstablishSessionAsync(player, account, server).ConfigureAwait(false))
        {
            return LoginResult.AccountAlreadyConnected;
        }

        // The account is free again after the last save. The player can also have gone before it was logged in.
        // It's told only once, because the account can belong to the next player by then.
        var isLoggedOff = 0;
        ValueTask LogOffAsync() => Interlocked.Exchange(ref isLoggedOff, 1) == 0 ? logins.LogOffAsync(account.LoginName, server.Id) : default;
        try
        {
            player.PlayerDisconnected += _ => LogOffAsync();
            if (JoinRequirementCheck.Refuse(player, account) is { } reason)
            {
                await LogOffAsync().ConfigureAwait(false);
                return reason;
            }

            if (await CompleteAsync(player, account).ConfigureAwait(false))
            {
                return LoginResult.Ok;
            }
        }
        catch
        {
            await LogOffAsync().ConfigureAwait(false);
            throw;
        }

        await LogOffAsync().ConfigureAwait(false);
        return LoginResult.ConnectionError;
    }

    /// <summary>
    /// Takes the account at the login server. If a player of the same account is just leaving this server, it waits up to 10 seconds
    /// until that one is saved.
    /// </summary>
    /// <remarks>Unconfirmed: a player who is still there keeps the account.</remarks>
    private static async ValueTask<bool> TryEstablishSessionAsync(Player player, Account account, IGameServerContext server)
    {
        var wasLeaving = false;
        for (var i = 0; !await server.LoginServer.TryLoginAsync(account.LoginName, server.Id).ConfigureAwait(false); i++)
        {
            // The other one isn't among the players any more for a moment before its account is free.
            wasLeaving |= (await server.GetPlayersAsync().ConfigureAwait(false))
                .Any(x => x.PlayerState.CurrentState.IsDisconnectedOrFinished() && string.Equals(x.Account?.LoginName, account.LoginName, StringComparison.OrdinalIgnoreCase));
            if (i == MaximumWaits || !wasLeaving || player.PlayerState.CurrentState != PlayerState.LoginScreen)
            {
                return false;
            }

            await server.Clock.Delay(WaitTime).ConfigureAwait(false);
        }

        return true;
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

    private static async ValueTask<bool> CompleteAsync(Player player, Account account)
    {
        player.Account = account;
        if (await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false))
        {
            return true;
        }

        player.Account = null;
        return false;
    }
}
