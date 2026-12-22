// <copyright file="IChatServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A server for private chats.</summary>
/// <remarks>Unconfirmed: only one spec has <see cref="GetIpAddressAsync"/>, and only the other one says that a registration can have no result.</remarks>
public interface IChatServer : IManageableServer
{
    /// <summary>Registers a client for a room.</summary>
    /// <param name="roomId">The identifier of the room.</param>
    /// <param name="clientName">The name of the client.</param>
    /// <returns>What the client needs to enter the room.</returns>
    /// <exception cref="ArgumentException">The room doesn't exist.</exception>
    /// <exception cref="ObjectDisposedException">The room is closing.</exception>
    ValueTask<ChatServerAuthenticationInfo?> RegisterClientAsync(ushort roomId, string clientName);

    /// <summary>Creates a room.</summary>
    /// <returns>The identifier of the room.</returns>
    /// <exception cref="InvalidOperationException">There is no free identifier.</exception>
    ValueTask<ushort> CreateChatRoomAsync();

    /// <summary>Gets the address for clients.</summary>
    /// <returns>The address.</returns>
    ValueTask<string> GetIpAddressAsync();
}
