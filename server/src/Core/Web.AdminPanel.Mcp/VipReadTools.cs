// <copyright file="VipReadTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP read tool for VIP tiers (§2.4.2).</summary>
public sealed class VipReadTools(
    AdminDiagnosticsOperations diagOps,
    ILogger<VipReadTools> logger)
{
    /// <summary>Lists configured VIP tiers (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(AdminDiagnosticsOperations), nameof(AdminDiagnosticsOperations.ListVipAsync))]
    public Task<CallToolResult> VipListAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => diagOps.ListVipAsync(cancellationToken).AsTask(), logger);
}
