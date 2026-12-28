// <copyright file="ConfigurationReadTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP read tools backed by <see cref="ConfigurationReadOperations"/> (§2.4.2).</summary>
public sealed class ConfigurationReadTools(
    ConfigurationReadOperations configOps,
    ILogger<ConfigurationReadTools> logger)
{
    /// <summary>Returns current global experience and level caps (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationReadOperations), nameof(ConfigurationReadOperations.GetRatesAsync))]
    public Task<CallToolResult> RatesGetAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => configOps.GetRatesAsync(cancellationToken).AsTask(), logger);
}
