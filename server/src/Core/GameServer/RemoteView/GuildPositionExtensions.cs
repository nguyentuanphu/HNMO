// <copyright file="GuildPositionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Converts the positions in a guild.</summary>
internal static class GuildPositionExtensions
{
    /// <summary>Gets a position as the client knows it.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The position.</returns>
    public static GuildMemberRole ToMemberRole(this GuildPosition position) => position switch
    {
        GuildPosition.NormalMember => GuildMemberRole.NormalMember,
        GuildPosition.GuildMaster => GuildMemberRole.GuildMaster,
        GuildPosition.BattleMaster => GuildMemberRole.BattleMaster,
        GuildPosition.AssistantMaster => GuildMemberRole.AssistantMaster,
        _ => GuildMemberRole.Undefined,
    };
}
