// <copyright file="GuildWarKillScorePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Counts the kills of a war between guilds.</summary>
[Guid("2D4E16CD-B7FF-4ED3-B4B1-4AABD04BAD71")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildWarKillScorePlugIn_Name), Description = nameof(PlugInResources.GuildWarKillScorePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GuildWarKillScorePlugIn : IAttackableGotKilledPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: that the kill of a pet or a summoned monster counts for its owner.</remarks>
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is Player loser && (killer as Player ?? killer.Owner as Player) is { GuildWarContext: { } war } winner)
        {
            war.Match.AddKill(winner, loser);
        }

        return default;
    }
}
