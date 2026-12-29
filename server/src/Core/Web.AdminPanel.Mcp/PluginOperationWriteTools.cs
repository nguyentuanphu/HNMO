// <copyright file="PluginOperationWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP write tools for plug-in operations (§2.4.2).</summary>
[McpServerToolType]
public sealed class PluginOperationWriteTools(
    PluginOperations pluginOps,
    ILogger<PluginOperationWriteTools> logger)
{
    /// <summary>Executes a mutating plug-in operation (<c>Operator</c>).</summary>
    /// <param name="operationName">The operation name.</param>
    /// <param name="argumentsJson">Optional JSON arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(PluginOperations), nameof(PluginOperations.ExecuteOperationAsync))]
    [McpServerTool(Name = "plugin_operations_execute")]
    public Task<CallToolResult> PluginOperationsExecuteAsync(string operationName, string? argumentsJson = null, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(operationName, nameof(operationName));
                AdminToolValidation.OptionalText(argumentsJson, nameof(argumentsJson), AdminToolValidation.MaxJsonLength);
                return pluginOps.ExecuteOperationAsync(operationName, argumentsJson, cancellationToken).AsTask();
            },
            logger);
}
