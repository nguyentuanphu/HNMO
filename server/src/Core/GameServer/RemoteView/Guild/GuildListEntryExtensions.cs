// <copyright file="GuildListEntryExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using HNMO.Interfaces;

/// <summary>
/// Describes the members of a guild for the client.
/// </summary>
internal static class GuildListEntryExtensions
{
    private const byte OfflineServerId = 0xFF;

    /// <summary>Gets the second number of the server on which a member plays, which also tells whether it's there.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The number.</returns>
    public static byte GetSecondServerId(this GuildListEntry member)
        => member.ServerId == OfflineServerId ? (byte)0x7F : (byte)(0x80 + member.ServerId);
}
