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
using ModelContextProtocol.Server;

/// <summary>MCP write tools for accounts, servers, Cash Shop, Castle Siege, logs, and online player moderation (§2.4.2).</summary>
[McpServerToolType]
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
    [McpServerTool(Name = "accounts_create")]
    public Task<CallToolResult> AccountsCreateAsync(string loginName, string password, string? email = null, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                AdminToolValidation.RequireText(password, nameof(password));
                AdminToolValidation.OptionalText(email, nameof(email), AdminToolValidation.MaxIdentifierLength);
                return accountOps.CreateAsync(loginName, password, email, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates an account's state.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="state">The target state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.SetStateAsync))]
    [McpServerTool(Name = "accounts_set_state")]
    public Task<CallToolResult> AccountsSetStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                AdminToolValidation.RequireDefinedEnum(state, nameof(state));
                return accountOps.SetStateAsync(loginName, state, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Resets an account's password.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="newPassword">The new password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.ResetPasswordAsync))]
    [McpServerTool(Name = "accounts_reset_password")]
    public Task<CallToolResult> AccountsResetPasswordAsync(string loginName, string newPassword, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                AdminToolValidation.RequireText(newPassword, nameof(newPassword));
                return accountOps.ResetPasswordAsync(loginName, newPassword, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Soft-deletes an account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.SoftDeleteAsync))]
    [McpServerTool(Name = "accounts_soft_delete")]
    public Task<CallToolResult> AccountsSoftDeleteAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                return accountOps.SoftDeleteAsync(loginName, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Restores a soft-deleted account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.RestoreAsync))]
    [McpServerTool(Name = "accounts_restore")]
    public Task<CallToolResult> AccountsRestoreAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                return accountOps.RestoreAsync(loginName, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Permanently deletes an account (<c>Administrator</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.PermanentDeleteAsync))]
    [McpServerTool(Name = "accounts_permanent_delete")]
    public Task<CallToolResult> AccountsPermanentDeleteAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                return accountOps.PermanentDeleteAsync(loginName, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Starts a server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ServerWriteOperations), nameof(ServerWriteOperations.StartAsync))]
    [McpServerTool(Name = "server_start")]
    public Task<CallToolResult> ServerStartAsync(int serverId, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                return serverOps.StartAsync(serverId, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Stops a server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ServerWriteOperations), nameof(ServerWriteOperations.StopAsync))]
    [McpServerTool(Name = "server_stop")]
    public Task<CallToolResult> ServerStopAsync(int serverId, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                return serverOps.StopAsync(serverId, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Grants Cash Shop coins (<c>CashShop</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="coinType">The coin type.</param>
    /// <param name="amount">The positive amount.</param>
    /// <param name="reason">Optional reason.</param>
    /// <param name="reference">Optional idempotency reference.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CashShopOperations), nameof(CashShopOperations.GrantAsync))]
    [McpServerTool(Name = "cash_shop_grant")]
    public Task<CallToolResult> CashShopGrantAsync(
        string loginName,
        CashShopCoinType coinType,
        int amount,
        string? reason = null,
        string? reference = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                AdminToolValidation.RequireDefinedEnum(coinType, nameof(coinType));
                AdminToolValidation.RequirePositive(amount, nameof(amount));
                AdminToolValidation.OptionalText(reason, nameof(reason));
                AdminToolValidation.OptionalText(reference, nameof(reference), AdminToolValidation.MaxIdentifierLength);
                return cashShopOps.GrantAsync(loginName, coinType, amount, reason, reference, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates Castle Siege tax rates (<c>Operator</c>).</summary>
    /// <param name="chaosTaxRate">Chaos tax rate.</param>
    /// <param name="storeTaxRate">Store tax rate.</param>
    /// <param name="huntZoneFee">Hunt zone fee.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.SetTaxesAsync))]
    [McpServerTool(Name = "castle_siege_set_taxes")]
    public Task<CallToolResult> CastleSiegeSetTaxesAsync(int chaosTaxRate, int storeTaxRate, int huntZoneFee, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(chaosTaxRate, nameof(chaosTaxRate));
                AdminToolValidation.RequireNonNegative(storeTaxRate, nameof(storeTaxRate));
                AdminToolValidation.RequireNonNegative(huntZoneFee, nameof(huntZoneFee));
                return castleSiegeOps.SetTaxesAsync(chaosTaxRate, storeTaxRate, huntZoneFee, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Clears Castle Siege tribute balance (<c>Operator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.ClearTributeAsync))]
    [McpServerTool(Name = "castle_siege_clear_tribute")]
    public Task<CallToolResult> CastleSiegeClearTributeAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.ClearTributeAsync(cancellationToken).AsTask(), logger);

    /// <summary>Updates the default Serilog minimum level (<c>Administrator</c>).</summary>
    /// <param name="level">Target Serilog level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AdminDiagnosticsOperations), nameof(AdminDiagnosticsOperations.SetLoggingLevelAsync))]
    [McpServerTool(Name = "logs_set_level")]
    public Task<CallToolResult> LogsSetLevelAsync(string level, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            async () =>
            {
                AdminToolValidation.RequireText(level, nameof(level));
                return (object)await diagnosticsOps.SetLoggingLevelAsync(level, cancellationToken).ConfigureAwait(false);
            },
            logger);

    /// <summary>Bans a player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="reason">The ban reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CharacterWriteOperations), nameof(CharacterWriteOperations.BanAsync))]
    [McpServerTool(Name = "players_ban")]
    public Task<CallToolResult> PlayersBanAsync(string characterName, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                AdminToolValidation.RequireText(reason, nameof(reason), AdminToolValidation.MaxTextLength);
                return characterOps.BanAsync(characterName, reason, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Disconnects an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CharacterWriteOperations), nameof(CharacterWriteOperations.DisconnectAsync))]
    [McpServerTool(Name = "players_disconnect")]
    public Task<CallToolResult> PlayersDisconnectAsync(string characterName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                return characterOps.DisconnectAsync(characterName, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Sets soft-deleted account retention days (<c>Administrator</c>).</summary>
    /// <param name="retentionDays">Retention days.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.SetDeletionRetentionDaysAsync))]
    [McpServerTool(Name = "accounts_delete_retention")]
    public Task<CallToolResult> AccountsDeleteRetentionAsync(int retentionDays, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(retentionDays, nameof(retentionDays));
                return accountOps.SetDeletionRetentionDaysAsync(retentionDays, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Purges expired soft-deleted accounts (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AccountWriteOperations), nameof(AccountWriteOperations.PurgeExpiredDeletedAccountsAsync))]
    [McpServerTool(Name = "accounts_purge_expired")]
    public Task<CallToolResult> AccountsPurgeExpiredAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => accountOps.PurgeExpiredDeletedAccountsAsync(cancellationToken).AsTask(), logger);

    /// <summary>Broadcasts an in-game message (<c>Operator</c>).</summary>
    /// <param name="message">The message text.</param>
    /// <param name="messageType">The message type.</param>
    /// <param name="serverId">Optional target server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ServerWriteOperations), nameof(ServerWriteOperations.SendMessageAsync))]
    [McpServerTool(Name = "server_send_message")]
    public Task<CallToolResult> ServerSendMessageAsync(
        string message,
        string messageType = "GoldenCenter",
        int? serverId = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(message, nameof(message), AdminToolValidation.MaxTextLength);
                AdminToolValidation.RequireText(messageType, nameof(messageType));
                AdminToolValidation.OptionalNonNegative(serverId, nameof(serverId));
                return serverOps.SendMessageAsync(message, messageType, serverId, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Removes a guild registration from Castle Siege (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="guildId">The guild ID.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.RemoveRegistrationAsync))]
    [McpServerTool(Name = "castle_siege_remove_registration")]
    public Task<CallToolResult> CastleSiegeRemoveRegistrationAsync(int serverId, Guid guildId, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                AdminToolValidation.RequireGuid(guildId, nameof(guildId));
                AdminToolValidation.RequireText(reason, nameof(reason), AdminToolValidation.MaxTextLength);
                return castleSiegeOps.RemoveRegistrationAsync(serverId, guildId, reason, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Resets the Castle Siege cycle (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.ResetCycleAsync))]
    [McpServerTool(Name = "castle_siege_reset_cycle")]
    public Task<CallToolResult> CastleSiegeResetCycleAsync(int serverId, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                AdminToolValidation.RequireText(reason, nameof(reason), AdminToolValidation.MaxTextLength);
                return castleSiegeOps.ResetCycleAsync(serverId, reason, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Sets the Castle Siege owner guild (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="guildName">The guild name.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.SetOwnerAsync))]
    [McpServerTool(Name = "castle_siege_set_owner")]
    public Task<CallToolResult> CastleSiegeSetOwnerAsync(int serverId, string guildName, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                AdminToolValidation.RequireText(guildName, nameof(guildName));
                AdminToolValidation.RequireText(reason, nameof(reason), AdminToolValidation.MaxTextLength);
                return castleSiegeOps.SetOwnerAsync(serverId, guildName, reason, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Sets the Castle Siege state (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="state">The target state.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.SetStateAsync))]
    [McpServerTool(Name = "castle_siege_set_state")]
    public Task<CallToolResult> CastleSiegeSetStateAsync(int serverId, string state, string reason, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                AdminToolValidation.RequireText(state, nameof(state));
                AdminToolValidation.RequireText(reason, nameof(reason), AdminToolValidation.MaxTextLength);
                return castleSiegeOps.SetStateAsync(serverId, state, reason, cancellationToken).AsTask();
            },
            logger);
}
