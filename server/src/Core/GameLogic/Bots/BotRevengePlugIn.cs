// <copyright file="BotRevengePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets bots go back to the place where a player has killed them, or keep away from it.</summary>
/// <remarks>Unconfirmed: deaths in events don't count.</remarks>
[Guid("29B871B0-FBCF-44D4-A677-8A9832AAC193")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BotRevengePlugIn_Name), Description = nameof(PlugInResources.BotRevengePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BotRevengePlugIn : IAttackableGotKilledPlugIn
{
    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is BotPlayer { CurrentMiniGame: null, CurrentMap: { } map } bot && (killer as Player ?? killer.Owner as Player) is { } player && player != bot)
        {
            bot.Navigator.OnKilledByPlayer(map.Definition, bot.Position);
            bot.SetOpponent(player);
        }

        return default;
    }
}
