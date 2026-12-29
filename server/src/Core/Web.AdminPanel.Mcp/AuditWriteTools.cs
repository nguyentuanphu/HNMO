// <copyright file="AuditWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP write tool for reverting audited changes (§2.4.2).</summary>
[McpServerToolType]
public sealed class AuditWriteTools(
    AuditRevertOperations revertOps,
    ILogger<AuditWriteTools> logger)
{
    /// <summary>Reverts a previously succeeded audit entry (<c>Administrator</c>).</summary>
    /// <param name="auditEntryId">The audit entry ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AuditRevertOperations), nameof(AuditRevertOperations.RevertAsync))]
    [McpServerTool(Name = "audit_revert")]
    public Task<CallToolResult> AuditRevertAsync(Guid auditEntryId, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireGuid(auditEntryId, nameof(auditEntryId));
                return revertOps.RevertAsync(auditEntryId, cancellationToken).AsTask();
            },
            logger);
}
