// <copyright file="ChatServerAuthenticationInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>What a client needs to enter a chat room.</summary>
/// <param name="index">The index of the client in the room.</param>
/// <param name="roomId">The identifier of the room.</param>
/// <param name="clientName">The name of the client.</param>
/// <param name="hostAddress">The address of the chat server.</param>
/// <param name="authenticationToken">The token which the client has to send.</param>
/// <remarks>Unconfirmed: the two specs differ in the types of the numbers and in the order of the last two texts. Name these two when calling it.</remarks>
public class ChatServerAuthenticationInfo(byte index, ushort roomId, string clientName, string hostAddress, string authenticationToken)
{
    private static readonly TimeSpan ValidDuration = TimeSpan.FromSeconds(30);

    /// <summary>Gets the index of the client in the room.</summary>
    public byte Index { get; } = index;

    /// <summary>Gets the identifier of the room.</summary>
    public ushort RoomId { get; } = roomId;

    /// <summary>Gets the name of the client.</summary>
    public string ClientName { get; } = clientName;

    /// <summary>Gets the address of the chat server.</summary>
    public string HostAddress { get; } = hostAddress;

    /// <summary>Gets the token which the client has to send.</summary>
    public string AuthenticationToken { get; } = authenticationToken;

    /// <summary>Gets the local time until which the client has to enter. The chat server compares it with its local time, so both have to be changed together.</summary>
    public DateTime AuthenticationRequiredUntil { get; } = DateTime.Now + ValidDuration;
}
