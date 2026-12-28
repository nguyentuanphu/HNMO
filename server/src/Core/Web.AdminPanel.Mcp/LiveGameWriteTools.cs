// <copyright file="LiveGameWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP write tools for live player manipulation (§2.4.2).</summary>
public sealed class LiveGameWriteTools(
    LiveGameOperations liveOps,
    ILogger<LiveGameWriteTools> logger)
{
    /// <summary>Teleports an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(LiveGameOperations), nameof(LiveGameOperations.TeleportPlayerAsync))]
    public Task<CallToolResult> PlayersTeleportAsync(string characterName, short mapNumber, byte x, byte y, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => liveOps.TeleportPlayerAsync(characterName, mapNumber, x, y, cancellationToken).AsTask(), logger);

    /// <summary>Sets an online player's level (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="level">The target level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(LiveGameOperations), nameof(LiveGameOperations.SetPlayerLevelAsync))]
    public Task<CallToolResult> PlayersSetLevelAsync(string characterName, int level, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => liveOps.SetPlayerLevelAsync(characterName, level, cancellationToken).AsTask(), logger);
}
