// <copyright file="CastleSiegeMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.Interfaces;

/// <summary>What the castle siege needs to know about the guild of a player.</summary>
/// <param name="GuildId">The persistent identifier of the guild.</param>
/// <param name="AllianceMasterId">The one of the leading guild of the alliance; without an alliance it's the guild itself.</param>
/// <param name="GuildName">The name of the guild.</param>
/// <param name="Position">The position of the player.</param>
internal sealed record CastleSiegeMember(Guid GuildId, Guid AllianceMasterId, string GuildName, GuildPosition Position)
{
    /// <summary>Gets a value indicating whether the player leads the whole alliance.</summary>
    public bool IsAllianceMaster => this.Position == GuildPosition.GuildMaster && this.GuildId == this.AllianceMasterId;

    /// <summary>Finds the guild of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The guild; <c>null</c> without one, or if the guild server doesn't know it.</returns>
    public static async ValueTask<CastleSiegeMember?> FindAsync(Player player)
    {
        if (player.GuildStatus is not { } status
            || player.GameContext is not IGameServerContext { GuildServer: { } guilds }
            || await guilds.GetPersistentGuildIdAsync(status.GuildId).ConfigureAwait(false) is not { } id)
        {
            return null;
        }

        var master = await guilds.GetPersistentAllianceMasterGuildIdAsync(status.GuildId).ConfigureAwait(false) ?? id;
        return new(id, master, await guilds.GetPersistentGuildNameAsync(id).ConfigureAwait(false) ?? string.Empty, status.Position);
    }
}
