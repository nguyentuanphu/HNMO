// <copyright file="PluginOperationReadTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP read tools for plug-in operations (§2.4.2).</summary>
[McpServerToolType]
public sealed class PluginOperationReadTools(
    PluginOperations pluginOps,
    ILogger<PluginOperationReadTools> logger)
{
    /// <summary>Lists available plug-in admin operations (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(PluginOperations), nameof(PluginOperations.ListOperationsAsync))]
    [McpServerTool(Name = "plugin_operations_list")]
    public Task<CallToolResult> PluginOperationsListAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => pluginOps.ListOperationsAsync(cancellationToken).AsTask(), logger);

    /// <summary>Invokes a read-only plug-in operation (<c>Viewer</c>).</summary>
    /// <param name="operationName">The operation name.</param>
    /// <param name="argumentsJson">Optional JSON arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(PluginOperations), nameof(PluginOperations.ReadOperationAsync))]
    [McpServerTool(Name = "plugin_operations_read")]
    public Task<CallToolResult> PluginOperationsReadAsync(string operationName, string? argumentsJson = null, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(operationName, nameof(operationName));
                AdminToolValidation.OptionalText(argumentsJson, nameof(argumentsJson), AdminToolValidation.MaxJsonLength);
                return pluginOps.ReadOperationAsync(operationName, argumentsJson, cancellationToken).AsTask();
            },
            logger);
}
