// <copyright file="AdminOperationReadTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP read tools for audit entries and Cash Shop balances (§2.4.2).</summary>
public sealed class AdminOperationReadTools(
    AdminOperationExecutor executor,
    CashShopOperations cashShopOps,
    ILogger<AdminOperationReadTools> logger)
{
    /// <summary>Lists recorded admin audit entries (<c>Administrator</c>).</summary>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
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
    public Task<CallToolResult> CashShopGetBalanceAsync(string loginName, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => cashShopOps.GetBalanceAsync(loginName, cancellationToken).AsTask(), logger);
}
