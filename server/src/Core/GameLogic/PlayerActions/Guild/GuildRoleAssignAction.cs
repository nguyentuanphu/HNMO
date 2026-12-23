// <copyright file="GuildRoleAssignAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;

/// <summary>Gives a member of the guild another position.</summary>
public class GuildRoleAssignAction
{
    /// <summary>Gives a member another position. The guild server knows how many members can have it.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="nickname">The name of the member.</param>
    /// <param name="newPosition">The position.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: nothing is shown if it isn't possible, and the guild master keeps the own position.</remarks>
    public async ValueTask AssignRoleAsync(Player player, string nickname, GuildPosition newPosition)
    {
        if (newPosition is not (GuildPosition.NormalMember or GuildPosition.BattleMaster or GuildPosition.AssistantMaster)
            || player.GuildStatus is not { Position: GuildPosition.GuildMaster, GuildId: var guildId }
            || player.Attributes is not { } attributes
            || string.Equals(nickname, player.Name, StringComparison.OrdinalIgnoreCase)
            || player.GameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return;
        }

        var level = (int)(attributes[Stats.Level] + attributes[Stats.MasterLevel]);
        await guilds.ChangeGuildMemberPositionByNameAsync(guildId, nickname, newPosition, level).ConfigureAwait(false);
    }
}
