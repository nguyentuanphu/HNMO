// <copyright file="UpdateDuelScorePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Counts the kills of a duel.</summary>
[Guid("C5CAC184-F8A9-41A0-A34E-04A07DB81F5E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateDuelScorePlugIn_Name), Description = nameof(PlugInResources.UpdateDuelScorePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class UpdateDuelScorePlugIn : IAttackableGotKilledPlugIn
{
    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is Player loser && (killer as Player ?? killer.Owner as Player) is { DuelRoom: { } room } winner)
        {
            room.AddKill(winner, loser);
        }

        return default;
    }
}
