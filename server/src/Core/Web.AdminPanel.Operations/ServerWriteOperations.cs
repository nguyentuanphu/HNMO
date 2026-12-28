// <copyright file="ServerWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for starting, stopping, and messaging servers (§2.4.2).</summary>
public sealed class ServerWriteOperations(
    AdminOperationExecutor executor,
    IEnumerable<IManageableServer> servers,
    ServerWriteOperations.IServerMessageBridge? messageBridge = null)
{
    /// <summary>Abstraction for broadcasting messages to game servers.</summary>
    public interface IServerMessageBridge
    {
        /// <summary>Broadcasts a message to one or all game servers.</summary>
        /// <param name="message">The message text.</param>
        /// <param name="messageType">The message type.</param>
        /// <param name="serverId">Optional target server ID.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>Number of servers notified.</returns>
        Task<int> SendMessageAsync(string message, string messageType, int? serverId, CancellationToken cancellationToken);
    }

    /// <summary>Starts a manageable server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> StartAsync(int serverId, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "server_start",
            new { serverId },
            async _ =>
            {
                var server = servers.FirstOrDefault(s => s.Id == serverId)
                    ?? throw new AdminResourceNotFoundException($"Server {serverId} was not found.", nameof(serverId));
                await server.StartAsync().ConfigureAwait(false);
                return new { serverId, state = server.ServerState.ToString() };
            },
            cancellationToken);

    /// <summary>Stops a manageable server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> StopAsync(int serverId, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "server_stop",
            new { serverId },
            async _ =>
            {
                var server = servers.FirstOrDefault(s => s.Id == serverId)
                    ?? throw new AdminResourceNotFoundException($"Server {serverId} was not found.", nameof(serverId));
                await server.ShutdownAsync().ConfigureAwait(false);
                return new { serverId, state = server.ServerState.ToString() };
            },
            cancellationToken);

    /// <summary>Broadcasts an in-game message (<c>Operator</c>).</summary>
    /// <param name="message">The message text.</param>
    /// <param name="messageType">The message type (<c>GoldenCenter</c> or <c>BlueNotice</c>).</param>
    /// <param name="serverId">Optional target server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> SendMessageAsync(
        string message,
        string messageType = "GoldenCenter",
        int? serverId = null,
        CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "server_send_message",
            new { message, messageType, serverId },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(message))
                {
                    throw new AdminOperationException("Message is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (messageBridge is null)
                {
                    throw new AdminOperationException("Server message bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                var delivered = await messageBridge.SendMessageAsync(message, messageType, serverId, cancellationToken).ConfigureAwait(false);
                return new { delivered, messageType, serverId };
            },
            cancellationToken);
}
