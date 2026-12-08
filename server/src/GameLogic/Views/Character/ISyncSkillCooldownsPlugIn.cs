// <copyright file="ISyncSkillCooldownsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.GameLogic.PlayerActions.Skills;

/// <summary>
/// View plug-in that sends the character's active Realm-scoped skill cooldowns to the client when entering the world
/// so relog/reconnect/device switches restore the accurate cooldown wipes without client-side leakage.
/// </summary>
public interface ISyncSkillCooldownsPlugIn : IViewPlugIn
{
    /// <summary>
    /// Sends the character's active remaining skill cooldowns to the connected client.
    /// </summary>
    /// <param name="cooldowns">The active cooldowns.</param>
    ValueTask SyncSkillCooldownsAsync(IReadOnlyList<RealmSkillCooldowns.ActiveCooldownEntry> cooldowns);
}
