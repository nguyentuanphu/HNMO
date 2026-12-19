// <copyright file="BoundItemAdmin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Security.Claims;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// K3 (admin): finds the account a stuck bound held item goes back to, by the id of the account which put it in
/// (<c>HeldByAccountId</c>), and writes durable admin panel audit records for the market and escrow pages.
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

    /// <summary>Records a durable audit entry when <see cref="IAdminAuditRepository"/> is registered.</summary>
    /// <param name="services">The component service provider.</param>
    /// <param name="authenticationState">The Blazor authentication state task, if present.</param>
    /// <param name="operation">The normalized operation identifier.</param>
    /// <param name="arguments">Secret-free argument projection.</param>
    /// <param name="result">Optional safe result projection.</param>
    /// <returns>A task representing the audit write.</returns>
    internal static async Task RecordAdminAuditAsync(
        IServiceProvider? services,
        Task<AuthenticationState>? authenticationState,
        string operation,
        object arguments,
        object? result = null)
    {
        if (services?.GetService<IAdminAuditRepository>() is not { } audit)
        {
            return;
        }

        var user = authenticationState is not null ? (await authenticationState.ConfigureAwait(true)).User : null;
        var principalName = user?.Identity?.Name ?? "admin";
        var principalId = user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? principalName;
        var id = Guid.NewGuid();
        var argsJson = JsonSerializer.Serialize(arguments);
        if (argsJson.Length > 16384)
        {
            argsJson = "{\"truncated\":true}";
        }

        var resultJson = result is null ? "{\"ok\":true}" : JsonSerializer.Serialize(result);
        if (resultJson.Length > 16384)
        {
            resultJson = "{\"truncated\":true}";
        }

        await audit.AddAsync(new AdminAuditEntry
        {
            Id = id,
            StartedAt = DateTime.UtcNow,
            PrincipalId = principalId,
            PrincipalName = principalName,
            Frontend = "panel",
            Operation = operation,
            ArgumentsJson = argsJson,
            Outcome = "Pending",
        }).ConfigureAwait(true);
        await audit.CompleteAsync(id, "Succeeded", resultJson).ConfigureAwait(true);
    }
}
