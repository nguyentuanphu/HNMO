// <copyright file="ConfigurationReadTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP read tools backed by <see cref="ConfigurationReadOperations"/>, <see cref="ContentActivationOperations"/>, and <see cref="ConfigurationTaskOperations"/> (§2.4.2).</summary>
[McpServerToolType]
public sealed class ConfigurationReadTools(
    ConfigurationReadOperations configOps,
    ContentActivationOperations contentOps,
    ConfigurationTaskOperations taskOps,
    ILogger<ConfigurationReadTools> logger)
{
    /// <summary>Returns current global experience and level caps (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationReadOperations), nameof(ConfigurationReadOperations.GetRatesAsync))]
    [McpServerTool(Name = "rates_get")]
    public Task<CallToolResult> RatesGetAsync(CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => configOps.GetRatesAsync(cancellationToken).AsTask(), logger);

    /// <summary>Lists content definitions and their activation status (<c>Viewer</c>).</summary>
    /// <param name="type">Content type.</param>
    /// <param name="isActive">Optional active state filter.</param>
    /// <param name="text">Case-insensitive substring filter.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ContentActivationOperations), nameof(ContentActivationOperations.ListAsync))]
    [McpServerTool(Name = "content_list")]
    public Task<CallToolResult> ContentListAsync(
        string type,
        bool? isActive = null,
        string text = "",
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(type, nameof(type));
                AdminToolValidation.OptionalText(text, nameof(text), AdminToolValidation.MaxIdentifierLength);
                AdminToolValidation.RequirePage(offset, limit);
                return contentOps.ListAsync(type, isActive, text, offset, limit, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Lists monster spawn areas on a map (<c>Viewer</c>).</summary>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationTaskOperations), nameof(ConfigurationTaskOperations.SpawnsListAsync))]
    [McpServerTool(Name = "spawns_list")]
    public Task<CallToolResult> SpawnsListAsync(
        short mapNumber,
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequirePage(offset, limit);
                return taskOps.SpawnsListAsync(mapNumber, offset, limit, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Explains effective drop groups for a monster on a map (<c>Viewer</c>).</summary>
    /// <param name="monsterNumber">The monster number.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationTaskOperations), nameof(ConfigurationTaskOperations.DropsExplainAsync))]
    [McpServerTool(Name = "drops_explain")]
    public Task<CallToolResult> DropsExplainAsync(
        short monsterNumber,
        short mapNumber,
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequirePage(offset, limit);
                return taskOps.DropsExplainAsync(monsterNumber, mapNumber, offset, limit, cancellationToken).AsTask();
            },
            logger);
}
