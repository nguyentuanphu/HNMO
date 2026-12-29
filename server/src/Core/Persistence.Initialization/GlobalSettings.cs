// <copyright file="GlobalSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.DataModel.Configuration;

/// <summary>Sets the values of the game which don't belong to a single thing.</summary>
public static class GlobalSettings
{
    /// <summary>Monster number for Dark Elf (Trainee Soldier) in Balgass Refuge.</summary>
    public const short DarkElfTraineeMonsterNumber = 412;

    /// <summary>Default Season 6 respawn delay for Dark Elf (Trainee Soldier).</summary>
    public static readonly TimeSpan DarkElfTraineeSeasonSixRespawnDelay = TimeSpan.FromSeconds(10);

    /// <summary>Default Season 9 respawn delay for Dark Elf (Trainee Soldier) (3 hours).</summary>
    public static readonly TimeSpan DarkElfTraineeSeasonNineRespawnDelay = TimeSpan.FromHours(3);

    /// <summary>Sets the values which all versions have.</summary>
    /// <param name="configuration">The configuration.</param>
    public static void Apply(GameConfiguration configuration)
    {
        configuration.ExperienceRate = 1;
        configuration.MaximumLevel = 400;
        configuration.MaximumMasterLevel = 200;
        configuration.MinimumMonsterLevelForMasterExperience = 95;
        configuration.ExperienceFormula = ExperienceFormulas.Character;
        configuration.MasterExperienceFormula = ExperienceFormulas.Master;
        configuration.InfoRange = 12;
        configuration.AreaSkillHitsPlayer = false;
        configuration.MaximumInventoryMoney = int.MaxValue;
        configuration.MaximumVaultMoney = int.MaxValue;
        configuration.PreventExperienceOverflow = false;
        configuration.ClampMoneyOnPickup = false;
        configuration.ExcellentItemDropLevelDelta = 25;
        configuration.RecoveryInterval = 3000;
        configuration.MaximumLetters = 50;
        configuration.LetterSendPrice = 1000;
        configuration.MaximumCharactersPerAccount = 5;
        configuration.MaximumPartySize = 5;
        configuration.CharacterNameRegex = "^[a-zA-Z0-9]{3,10}$";
        configuration.MaximumPasswordLength = 20;
        configuration.ShouldDropMoney = true;
        configuration.ItemDropDuration = TimeSpan.FromSeconds(20);
        configuration.MoneyDropDuration = TimeSpan.FromSeconds(15);
        configuration.MaximumItemOptionLevelDrop = 3;
        configuration.DamagePerOneItemDurability = 69;
        configuration.DamagePerOnePetDurability = 100;
        configuration.HitsPerOneItemDurability = 564;
    }

    /// <summary>Sets the values which are different in Season 9.</summary>
    /// <param name="configuration">The configuration.</param>
    public static void ApplySeasonNine(GameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.MaximumMasterLevel = 330;

        foreach (var monster in configuration.Monsters)
        {
            if (monster.Number == DarkElfTraineeMonsterNumber
                && (monster.RespawnDelay <= TimeSpan.Zero || monster.RespawnDelay == DarkElfTraineeSeasonSixRespawnDelay))
            {
                monster.RespawnDelay = DarkElfTraineeSeasonNineRespawnDelay;
            }
        }
    }

    /// <summary>Sets the values which are different in Classic 0.97d.</summary>
    /// <param name="configuration">The configuration.</param>
    public static void ApplyClassic(GameConfiguration configuration)
    {
        configuration.MaximumLevel = 350;
        configuration.MaximumMasterLevel = 0;
        configuration.MasterExperienceRate = 0;
        configuration.MinimumMonsterLevelForMasterExperience = 255;
    }
}
