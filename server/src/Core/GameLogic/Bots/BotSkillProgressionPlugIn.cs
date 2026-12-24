// <copyright file="BotSkillProgressionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets bots spend their points and learn their skills when they get a level.</summary>
[Guid("D1F4A7C2-6B3E-4A59-8E71-9C0D2F5B6A84")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BotSkillProgressionPlugIn_Name), Description = nameof(PlugInResources.BotSkillProgressionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BotSkillProgressionPlugIn : ICharacterLevelUpPlugIn
{
    /// <summary>Lets a bot do whatever it has missed: its next class, its points, its skills and its equipment. It happens at its next step.</summary>
    /// <param name="player">The player. Nothing happens if it's no bot.</param>
    public static void CatchUpPendingProgress(Player player)
    {
        if (player is BotPlayer bot && bot.TryReserveProgress())
        {
            bot.AddPendingAction(() => CatchUpAsync(bot));
        }
    }

    /// <inheritdoc />
    public ValueTask CharacterLeveledUpAsync(Player player)
    {
        CatchUpPendingProgress(player);
        return default;
    }

    private static async ValueTask CatchUpAsync(BotPlayer bot)
    {
        bot.EndProgress();
        if (bot.AwaitsMasterRestart || await BotMasterHandler.TryEvolveAsync(bot).ConfigureAwait(false))
        {
            // The rest follows when it comes again.
            return;
        }

        await BotStatHandler.SpendPointsAsync(bot).ConfigureAwait(false);
        await BotMasterHandler.TrySpendMasterPointsAsync(bot).ConfigureAwait(false);
        await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false);
        await BotSkillHandler.TryLearnSkillsAsync(bot).ConfigureAwait(false);
        await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        await BotJewelHandler.TryUpgradeGearAsync(bot).ConfigureAwait(false);
    }
}
