// <copyright file="BoundItemAdmin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Security.Claims;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;

/// <summary>
/// K3 (admin): finds the account a stuck bound held item goes back to, by the id of the account which put it in
/// (<c>HeldByAccountId</c>), and executes admin mutations through <see cref="AdminOperationExecutor"/>.
/// </summary>
internal static class BoundItemAdmin
{
    /// <summary>Gets the login name of the account which held the item.</summary>
    /// <param name="provider">The persistence context provider.</param>
    /// <param name="configurationSource">The game configuration source.</param>
    /// <param name="accountId">The account's id.</param>
    /// <returns>The login; <c>null</c> when the id is empty or the account no longer exists.</returns>
    internal static async Task<string?> FindHolderLoginAsync(IPersistenceContextProvider provider, IDataSource<GameConfiguration> configurationSource, Guid accountId)
    {
        if (accountId == Guid.Empty)
        {
            return null;
        }

        var configuration = await configurationSource.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(false);
        using var context = provider.CreateNewPlayerContext(configuration);
        var account = await context.GetByIdAsync<Account>(accountId).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(account?.LoginName) ? null : account.LoginName;
    }

    /// <summary>Executes an administrator-scoped action through <see cref="AdminOperationExecutor"/> with fail-closed durable audit.</summary>
    /// <typeparam name="T">The action result type.</typeparam>
    /// <param name="executor">The operation executor enforcing authorization and pre-execution durable audit.</param>
    /// <param name="toastService">The toast service surfacing refusal or audit availability errors.</param>
    /// <param name="operation">The normalized operation identifier.</param>
    /// <param name="arguments">Secret-free argument projection.</param>
    /// <param name="action">The mutation delegate.</param>
    /// <param name="succeeded">Optional predicate classifying whether the return value succeeded.</param>
    /// <returns>Whether execution completed without throwing, paired with the action result.</returns>
    internal static async ValueTask<(bool Executed, T? Result)> ExecuteAdministratorAsync<T>(
        AdminOperationExecutor executor,
        IToastService toastService,
        string operation,
        object arguments,
        Func<AdminActor, ValueTask<T>> action,
        Func<T, bool>? succeeded = null)
    {
        try
        {
            var result = await executor.ExecuteAsync(
                AdminRoles.Administrator,
                operation,
                arguments,
                action,
                default,
                succeeded).ConfigureAwait(true);
            return (true, result);
        }
        catch (AdminOperationException ex)
        {
            toastService.ShowError(ex.Message);
            return (false, default);
        }
    }
}
