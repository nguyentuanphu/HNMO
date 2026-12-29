// <copyright file="AdminOperationReadTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP read tools for audit entries, Cash Shop balances, Castle Siege, and logs (§2.4.2).</summary>
[McpServerToolType]
public sealed class AdminOperationReadTools(
    AdminOperationExecutor executor,
    CashShopOperations cashShopOps,
    CastleSiegeOperations castleSiegeOps,
    AdminDiagnosticsOperations diagnosticsOps,
    ILogger<AdminOperationReadTools> logger)
{
    /// <summary>Lists recorded admin audit entries (<c>Administrator</c>).</summary>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [McpServerTool(Name = "audit_list")]
    public Task<CallToolResult> AuditListAsync(int offset = 0, int limit = 25, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync<object>(
            async () =>
            {
                await executor.RequireAsync(nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
                AdminReadResult.ValidatePage(offset, limit);
                var (items, total) = await executor.Audit.ReadAsync(offset, limit, cancellationToken).ConfigureAwait(false);
                return AdminReadResult.Page(items, total, offset, limit);
            },
            logger);

    /// <summary>Gets Cash Shop coin balances for an account (<c>CashShop</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CashShopOperations), nameof(CashShopOperations.GetBalanceAsync))]
    [McpServerTool(Name = "cash_shop_get_balance")]
    public Task<CallToolResult> CashShopGetBalanceAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(loginName, nameof(loginName));
                return cashShopOps.GetBalanceAsync(loginName, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Gets Castle Siege state (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CastleSiegeOperations), nameof(CastleSiegeOperations.GetAsync))]
    [McpServerTool(Name = "castle_siege_get")]
    public Task<CallToolResult> CastleSiegeGetAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => castleSiegeOps.GetAsync(cancellationToken).AsTask(), logger);

    /// <summary>Reads current Serilog minimum levels (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AdminDiagnosticsOperations), nameof(AdminDiagnosticsOperations.GetLoggingLevelAsync))]
    [McpServerTool(Name = "logs_get_level")]
    public Task<CallToolResult> LogsGetLevelAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(async () => (object)await diagnosticsOps.GetLoggingLevelAsync(cancellationToken).ConfigureAwait(false), logger);

    /// <summary>Searches recent log lines (<c>Administrator</c>).</summary>
    /// <param name="query">Optional search query.</param>
    /// <param name="limit">Maximum lines (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AdminDiagnosticsOperations), nameof(AdminDiagnosticsOperations.SearchLogsAsync))]
    [McpServerTool(Name = "logs_search")]
    public Task<CallToolResult> LogsSearchAsync(string? query = null, int limit = 50, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.OptionalText(query, nameof(query));
                AdminToolValidation.RequirePage(0, limit);
                return diagnosticsOps.SearchLogsAsync(query, limit, cancellationToken).AsTask();
            },
            logger);
}
