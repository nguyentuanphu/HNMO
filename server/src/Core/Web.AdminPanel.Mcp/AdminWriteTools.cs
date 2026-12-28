// <copyright file="AdminWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP write tools for accounts, servers, Cash Shop, Castle Siege, logs, and online player moderation (§2.4.2).</summary>
public sealed class AdminWriteTools(
    AccountWriteOperations accountOps,
    ServerWriteOperations serverOps,
    CashShopOperations cashShopOps,
    CastleSiegeOperations castleSiegeOps,
    AdminDiagnosticsOperations diagnosticsOps,
    CharacterWriteOperations characterOps,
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

    /// <summary>Grants Cash Shop coins (<c>CashShop</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="amount">The positive amount.</param>
    /// <param name="reason">Optional reason.</param>
    /// <param name="reference">Optional idempotency reference.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CashShopOperations), nameof(CashShopOperations.GrantAsync))]
    public Task<CallToolResult> CashShopGrantAsync(
        string loginName,
        CashShopCoinType coinType,
        int amount,
        string? reason = null,
        string? reference = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => cashShopOps.GrantAsync(loginName, coinType, amount, reason, reference, cancellationToken).AsTask(), logger);

    /// <summary>Updates Castle Siege tax rates (<c>Operator</c>).</summary>
    /// <param name="chaosTaxRate">Chaos tax rate.</param>
    /// <param name="storeTaxRate">Store tax rate.</param>
    /// <param name="huntZoneFee">Hunt zone fee.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.SetTaxesAsync))]
    public Task<CallToolResult> CastleSiegeSetTaxesAsync(int chaosTaxRate, int storeTaxRate, int huntZoneFee, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.SetTaxesAsync(chaosTaxRate, storeTaxRate, huntZoneFee, cancellationToken).AsTask(), logger);

    /// <summary>Clears Castle Siege tribute balance (<c>Operator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.ClearTributeAsync))]
    public Task<CallToolResult> CastleSiegeClearTributeAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.ClearTributeAsync(cancellationToken).AsTask(), logger);

    /// <summary>Updates the default Serilog minimum level (<c>Administrator</c>).</summary>
    /// <param name="level">Target Serilog level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AdminDiagnosticsOperations), nameof(AdminDiagnosticsOperations.SetLoggingLevelAsync))]
    public Task<CallToolResult> LogsSetLevelAsync(string level, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(async () => (object)await diagnosticsOps.SetLoggingLevelAsync(level, cancellationToken).ConfigureAwait(false), logger);

    /// <summary>Bans a player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="reason">The ban reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CharacterWriteOperations), nameof(CharacterWriteOperations.BanAsync))]
    public Task<CallToolResult> PlayersBanAsync(string characterName, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => characterOps.BanAsync(characterName, reason, cancellationToken).AsTask(), logger);

    /// <summary>Disconnects an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CharacterWriteOperations), nameof(CharacterWriteOperations.DisconnectAsync))]
    public Task<CallToolResult> PlayersDisconnectAsync(string characterName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => characterOps.DisconnectAsync(characterName, cancellationToken).AsTask(), logger);

    /// <summary>Sets soft-deleted account retention days (<c>Administrator</c>).</summary>
    /// <param name="retentionDays">Retention days.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.SetDeletionRetentionDaysAsync))]
    public Task<CallToolResult> AccountsDeleteRetentionAsync(int retentionDays, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.SetDeletionRetentionDaysAsync(retentionDays, cancellationToken).AsTask(), logger);

    /// <summary>Purges expired soft-deleted accounts (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.PurgeExpiredDeletedAccountsAsync))]
    public Task<CallToolResult> AccountsPurgeExpiredAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.PurgeExpiredDeletedAccountsAsync(cancellationToken).AsTask(), logger);

    /// <summary>Broadcasts an in-game message (<c>Operator</c>).</summary>
    /// <param name="message">The message text.</param>
    /// <param name="messageType">The message type.</param>
    /// <param name="serverId">Optional target server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ServerWriteOperations), nameof(ServerWriteOperations.SendMessageAsync))]
    public Task<CallToolResult> ServerSendMessageAsync(
        string message,
        string messageType = "GoldenCenter",
        int? serverId = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => serverOps.SendMessageAsync(message, messageType, serverId, cancellationToken).AsTask(), logger);

    /// <summary>Removes a guild registration from Castle Siege (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="guildId">The guild ID.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.RemoveRegistrationAsync))]
    public Task<CallToolResult> CastleSiegeRemoveRegistrationAsync(int serverId, Guid guildId, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.RemoveRegistrationAsync(serverId, guildId, reason, cancellationToken).AsTask(), logger);

    /// <summary>Resets the Castle Siege cycle (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.ResetCycleAsync))]
    public Task<CallToolResult> CastleSiegeResetCycleAsync(int serverId, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.ResetCycleAsync(serverId, reason, cancellationToken).AsTask(), logger);

    /// <summary>Sets the Castle Siege owner guild (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="guildName">The guild name.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.SetOwnerAsync))]
    public Task<CallToolResult> CastleSiegeSetOwnerAsync(int serverId, string guildName, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.SetOwnerAsync(serverId, guildName, reason, cancellationToken).AsTask(), logger);

    /// <summary>Sets the Castle Siege state (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="state">The target state.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.SetStateAsync))]
    public Task<CallToolResult> CastleSiegeSetStateAsync(int serverId, string state, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.SetStateAsync(serverId, state, reason, cancellationToken).AsTask(), logger);
}
