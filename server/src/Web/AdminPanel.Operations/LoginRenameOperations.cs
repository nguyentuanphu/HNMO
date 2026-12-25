// <copyright file="LoginRenameOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.LoginNames;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The change of a login name, which the next start of HNMO carries out in all seasons (<see cref="LoginRenameRequests"/>).
/// </summary>
/// <param name="executor">The authorization and audit service.</param>
/// <param name="services">The services, for the check of the databases and the list of banned words.</param>
public sealed partial class LoginRenameOperations(AdminOperationExecutor executor, IServiceProvider services)
{
    /// <summary>Gets the save folder with the list of the changes.</summary>
    internal string SaveDirectory { get; init; } = HnmoSaveFolder.Default.Directory;

    /// <summary>Finds what the page of an account shows: the change which is open, or else the last one which ended.</summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <returns>The change, or <c>null</c>, when there was none.</returns>
    /// <exception cref="System.IO.InvalidDataException">The list is damaged.</exception>
    [NotExposedToAgents("Another login name is the host's own decision: it changes all seasons and the player has to be told. It's on the page of the account.")]
    public LoginRenameRequest? Find(string loginName)
    {
        bool IsOf(LoginRenameRequest request)
            => string.Equals(request.State == LoginRenameState.Done ? request.NewName : request.OldName, loginName, StringComparison.OrdinalIgnoreCase);

        var all = LoginRenameRequests.Read(this.SaveDirectory);
        return all.LastOrDefault(r => r.IsOpen && IsOf(r)) ?? all.LastOrDefault(IsOf);
    }

    /// <summary>Asks for another login name. Everything which can be checked now is checked now.</summary>
    /// <param name="loginName">The present login name.</param>
    /// <param name="newName">The new login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>One of <see cref="LoginRenameReason"/> why it's not possible, or <c>null</c>, when it waits for the next start now.</returns>
    [NotExposedToAgents("Another login name is the host's own decision: it changes all seasons and the player has to be told. It's on the page of the account.")]
    public async ValueTask<string?> RequestAsync(string loginName, string newName, CancellationToken cancellationToken)
    {
        newName = newName.Trim();
        string? reason = null;
        await executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_change_login_name",
            new { loginName, change = $"{loginName} -> {newName}" },
            async _ =>
            {
                reason = await this.FindReasonAsync(loginName, newName, cancellationToken).ConfigureAwait(false);
                if (reason is null)
                {
                    var actor = await executor.RequireAsync(AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
                    reason = LoginRenameRequests.TryAdd(this.SaveDirectory, loginName, newName, actor.Name, DateTime.UtcNow) ? null : LoginRenameReason.NameTaken;
                }

                return new JsonObject { ["loginName"] = loginName, ["newName"] = newName, ["status"] = reason ?? "waits_for_next_start" };
            },
            cancellationToken).ConfigureAwait(false);
        return reason;
    }

    /// <summary>Takes back a change which still waits.</summary>
    /// <param name="loginName">The present login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, when none waits any more.</returns>
    [NotExposedToAgents("Another login name is the host's own decision: it changes all seasons and the player has to be told. It's on the page of the account.")]
    public async ValueTask<bool> CancelAsync(string loginName, CancellationToken cancellationToken)
    {
        var isCancelled = false;
        await executor.ExecuteAsync(
            AdminRoles.Administrator,
            "accounts_cancel_login_name_change",
            new { loginName },
            _ =>
            {
                isCancelled = LoginRenameRequests.TryCancel(this.SaveDirectory, loginName);
                return ValueTask.FromResult(new JsonObject { ["loginName"] = loginName, ["cancelled"] = isCancelled });
            },
            cancellationToken).ConfigureAwait(false);
        return isCancelled;
    }

    [GeneratedRegex("^[A-Za-z0-9]{3,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidName();

    private async ValueTask<string?> FindReasonAsync(string loginName, string newName, CancellationToken cancellationToken)
    {
        // The account keeps its name when only large and small letters differ: every sign-in treats them as the same.
        if (!ValidName().IsMatch(newName) || string.Equals(loginName, newName, StringComparison.OrdinalIgnoreCase))
        {
            return LoginRenameReason.NameInvalid;
        }

        GameConfiguration? configuration = null;
        if (services.GetService<IDataSource<GameConfiguration>>() is { } configurations)
        {
            try
            {
                configuration = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (OwnerNotFoundException)
            {
                // The shared panel has no world of its own; the default list of banned words counts.
            }
        }

        if (BannedWordsPlugIn.EvaluateForAdminOrRegistration(newName, configuration).IsMatched)
        {
            return LoginRenameReason.NameReserved;
        }

        return services.GetService<ILoginNameCheck>() is { } check
            ? (await check.CheckAsync(loginName, newName, cancellationToken).ConfigureAwait(false))?.Reason
            : LoginRenameReason.CannotRead;
    }
}
