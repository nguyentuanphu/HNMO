// <copyright file="LiveGameWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP write tools for live player manipulation (§2.4.2).</summary>
[McpServerToolType]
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
    [McpServerTool(Name = "players_teleport")]
    public Task<CallToolResult> PlayersTeleportAsync(string characterName, short mapNumber, byte x, byte y, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                return liveOps.TeleportPlayerAsync(characterName, mapNumber, x, y, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Sets an online player's level (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="level">The target level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(LiveGameOperations), nameof(LiveGameOperations.SetPlayerLevelAsync))]
    [McpServerTool(Name = "players_set_level")]
    public Task<CallToolResult> PlayersSetLevelAsync(string characterName, int level, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                AdminToolValidation.RequirePositive(level, nameof(level));
                return liveOps.SetPlayerLevelAsync(characterName, level, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Triggers an eligible mini-game or world event start immediately (<c>Operator</c>).</summary>
    /// <param name="serverId">Actual game server identifier.</param>
    /// <param name="eventType">Invariant type from <c>events_schedule</c>.</param>
    /// <param name="restart">Explicitly allow removal of a running event before restarting it.</param>
    /// <param name="apply">Apply only after approving the event preview.</param>
    /// <param name="confirmationToken">Single-use token from the identical preview.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(LiveGameOperations), nameof(LiveGameOperations.StartEventAsync))]
    [McpServerTool(Name = "events_start")]
    public Task<CallToolResult> EventsStartAsync(
        int serverId,
        string eventType,
        bool restart = false,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireNonNegative(serverId, nameof(serverId));
                AdminToolValidation.RequireText(eventType, nameof(eventType));
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return liveOps.StartEventAsync(serverId, eventType, restart, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Delivers an item to an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">Exact online character name.</param>
    /// <param name="item">Item specification.</param>
    /// <param name="apply">Apply only after approving the preview.</param>
    /// <param name="confirmationToken">Single-use token from the identical preview.</param>
    /// <param name="reason">Why the item is given.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(LiveGameOperations), nameof(LiveGameOperations.GiveItemAsync))]
    [McpServerTool(Name = "players_give_item")]
    public Task<CallToolResult> PlayersGiveItemAsync(
        string characterName,
        AdminItemGrantSpec item,
        bool apply = false,
        string? confirmationToken = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                AdminToolValidation.RequireNotNull(item, nameof(item));
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                AdminToolValidation.OptionalText(reason, nameof(reason));
                return liveOps.GiveItemAsync(characterName, item, apply, confirmationToken, reason, cancellationToken).AsTask();
            },
            logger);
}
