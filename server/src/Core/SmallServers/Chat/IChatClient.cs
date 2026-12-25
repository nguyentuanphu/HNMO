// <copyright file="IChatClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

/// <summary>
/// Represents a client session connected to a <see cref="ChatServer"/>.
/// </summary>
public interface IChatClient
{
    /// <summary>
    /// Occurs when the chat client session has disconnected and completed cleanup.
    /// </summary>
    event EventHandler? Disconnected;

    /// <summary>
    /// Gets or sets the room-scoped participant index assigned during authentication.
    /// </summary>
    byte Index { get; set; }

    /// <summary>
    /// Gets or sets the authenticated character nickname of the participant.
    /// </summary>
    string? Nickname { get; set; }

    /// <summary>
    /// Gets the local timestamp of the most recent valid <c>C1</c> packet received from this client.
    /// </summary>
    DateTime LastActivity { get; }

    /// <summary>
    /// Sends a <c>Xor3</c>-encoded UTF-8 chat message (up to 250 UTF-8 bytes) to this client.
    /// </summary>
    /// <param name="senderId">The authenticated sender index.</param>
    /// <param name="message">The plaintext UTF-8 message.</param>
    /// <returns>A task representing the asynchronous send operation.</returns>
    ValueTask SendMessageAsync(byte senderId, string message);

    /// <summary>
    /// Sends the full room participant list snapshot to this client.
    /// </summary>
    /// <param name="clients">The currently connected room participants.</param>
    /// <returns>A task representing the asynchronous send operation.</returns>
    ValueTask SendChatRoomClientListAsync(IReadOnlyCollection<IChatClient> clients);

    /// <summary>
    /// Sends a single participant join/leave delta notification to this client.
    /// </summary>
    /// <param name="updatedClientId">The participant index that joined or left.</param>
    /// <param name="updatedClientName">The participant nickname.</param>
    /// <param name="updateType">Whether the participant joined or left.</param>
    /// <returns>A task representing the asynchronous send operation.</returns>
    ValueTask SendChatRoomClientUpdateAsync(byte updatedClientId, string updatedClientName, ChatRoomClientUpdateType updateType);

    /// <summary>
    /// Removes the client from any joined room and closes its underlying network connection idempotently.
    /// </summary>
    /// <returns>A task representing the asynchronous logoff operation.</returns>
    ValueTask LogOffAsync();
}
