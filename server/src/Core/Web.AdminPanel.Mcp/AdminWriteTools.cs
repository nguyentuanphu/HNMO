// <copyright file="AdminWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP write tools backed by <see cref="AccountWriteOperations"/> and <see cref="ServerWriteOperations"/> (§2.4.2).</summary>
public sealed class AdminWriteTools(
    AccountWriteOperations accountOps,
    ServerWriteOperations serverOps,
    ILogger<AdminWriteTools> logger)
{
    /// <summary>Creates a new player account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The plaintext password.</param>
    /// <param name="email">Optional email address.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.CreateAsync))]
    public Task<CallToolResult> AccountsCreateAsync(string loginName, string password, string? email = null, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.CreateAsync(loginName, password, email, cancellationToken).AsTask(), logger);

    /// <summary>Updates an account's state.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="state">The target state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.SetStateAsync))]
    public Task<CallToolResult> AccountsSetStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.SetStateAsync(loginName, state, cancellationToken).AsTask(), logger);

    /// <summary>Resets an account's password.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.ResetPasswordAsync))]
    public Task<CallToolResult> AccountsResetPasswordAsync(string loginName, string newPassword, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.ResetPasswordAsync(loginName, newPassword, cancellationToken).AsTask(), logger);

    /// <summary>Soft-deletes an account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.SoftDeleteAsync))]
    public Task<CallToolResult> AccountsSoftDeleteAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.SoftDeleteAsync(loginName, cancellationToken).AsTask(), logger);

    /// <summary>Restores a soft-deleted account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.RestoreAsync))]
    public Task<CallToolResult> AccountsRestoreAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.RestoreAsync(loginName, cancellationToken).AsTask(), logger);

    /// <summary>Permanently deletes an account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.PermanentDeleteAsync))]
    public Task<CallToolResult> AccountsPermanentDeleteAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.PermanentDeleteAsync(loginName, cancellationToken).AsTask(), logger);

    /// <summary>Starts a server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ServerWriteOperations), nameof(ServerWriteOperations.StartAsync))]
    public Task<CallToolResult> ServerStartAsync(int serverId, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => serverOps.StartAsync(serverId, cancellationToken).AsTask(), logger);

    /// <summary>Stops a server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ServerWriteOperations), nameof(ServerWriteOperations.StopAsync))]
    public Task<CallToolResult> ServerStopAsync(int serverId, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => serverOps.StopAsync(serverId, cancellationToken).AsTask(), logger);
}
