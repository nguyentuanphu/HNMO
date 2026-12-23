// <copyright file="IncreaseStatsAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views.Character;

/// <summary>Adds free points to a stat.</summary>
public class IncreaseStatsAction
{
    /// <summary>Adds points, as many as the character has and as the stat can take.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targetAttribute">The stat.</param>
    /// <param name="amount">The requested points.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: a refused request is answered with 0 points. A game master may ask without free points too, but gets none for that. A
    /// stat without a maximum has no limit.
    /// </remarks>
    public ValueTask IncreaseStatsAsync(Player player, AttributeDefinition targetAttribute, ushort amount = 1) => player.RunPersistenceExclusiveAsync(() =>
    {
        if (player.Attributes is not { } attributes || player.SelectedCharacter is not { } character)
        {
            return default;
        }

        var points = 0;
        if (character.CharacterClass?.GetStatAttribute(targetAttribute) is { IncreasableByPlayer: true, Attribute: { } stat })
        {
            var maximum = stat.MaximumValue is { } value and < int.MaxValue ? (int)value : int.MaxValue;
            points = PointLimits.GetStatPoints(amount, character.LevelUpPoints, (int)attributes[stat], maximum);
            if (points > 0)
            {
                character.LevelUpPoints -= points;
                attributes[stat] += points;
            }
        }

        return player.InvokeViewPlugInAsync<IStatIncreaseResultPlugIn>(x => x.StatIncreaseResultAsync(targetAttribute, (ushort)points));
    });
}
