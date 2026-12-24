// <copyright file="HealingHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Skills;

/// <summary>Lets a character without a client drink potions and heal itself and its party.</summary>
/// <remarks>
/// As before, the healing costs nothing, needs nothing, and also works in the safe zone or while the character is stunned. Unconfirmed: a potion
/// and a healing are possible in the same step, the player and its party share the time between two healings, and only what is in the bag is drunk.
/// </remarks>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
public sealed class HealingHandler(OfflinePlayer player, IMuHelperSettings? config)
{
    private const byte PotionGroup = 14;
    private const int HealSkill = 26;
    private const int ManaPotionThresholdPercent = 30;
    private const int MaximumReplacedSkills = 10;

    private static readonly TimeSpan PotionCooldown = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan HealCooldown = TimeSpan.FromSeconds(2);

    /// <summary>The numbers of the potions, the best one first.</summary>
    private static readonly short[] HealthPotions = [3, 2, 1, 0];
    private static readonly short[] ManaPotions = [6, 5, 4];

    private readonly ItemConsumeAction _action = new();
    private DateTime _nextHealthPotion;
    private DateTime _nextManaPotion;
    private DateTime _nextHeal;

    /// <summary>Drinks and heals if it's needed.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PerformHealthRecoveryAsync()
    {
        if (config is null || !player.IsAlive)
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        if (config.UseHealPotion && now >= this._nextHealthPotion && GetPercent(player, Stats.CurrentHealth, Stats.MaximumHealth) < config.PotionThresholdPercent && await this.DrinkAsync(HealthPotions).ConfigureAwait(false))
        {
            this._nextHealthPotion = now + PotionCooldown;
        }

        if (config.UseManaPotion && now >= this._nextManaPotion && GetPercent(player, Stats.CurrentMana, Stats.MaximumMana) < ManaPotionThresholdPercent && await this.DrinkAsync(ManaPotions).ConfigureAwait(false))
        {
            this._nextManaPotion = now + PotionCooldown;
        }

        if (now >= this._nextHeal && this.FindPatient(config) is { } patient && await this.HealAsync(patient).ConfigureAwait(false))
        {
            this._nextHeal = now + HealCooldown;
        }
    }

    private static float GetPercent(Player who, AttributeDefinition current, AttributeDefinition maximum)
        => who.Attributes is { } attributes ? attributes[current] * 100 / Math.Max(1, attributes[maximum]) : 100;

    private static bool IsHeal(SkillEntry entry)
    {
        var skill = entry.Skill;
        for (var i = 0; i <= MaximumReplacedSkills && skill is not null; i++)
        {
            if (skill.Number == HealSkill)
            {
                return true;
            }

            skill = skill.MasterDefinition?.ReplacedSkill;
        }

        return false;
    }

    private async ValueTask<bool> DrinkAsync(short[] numbers)
    {
        var potions = player.Inventory?.Items.Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && x.Durability >= 1 && x.Definition?.Group == PotionGroup).ToList() ?? [];
        if (numbers.Select(number => potions.Find(x => x.Definition!.Number == number)).FirstOrDefault(x => x is not null) is not { } potion)
        {
            return false;
        }

        await this._action.HandleConsumeRequestAsync(player, potion.ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);
        return true;
    }

    private Player? FindPatient(IMuHelperSettings settings)
    {
        if (settings.AutoHeal && GetPercent(player, Stats.CurrentHealth, Stats.MaximumHealth) < settings.HealThresholdPercent)
        {
            return player;
        }

        return settings is { SupportParty: true, AutoHealParty: true }
            ? OfflineParty.GetMembersInRange(player, settings.HuntingRange)
                .Select(x => (Member: x, Percent: GetPercent(x, Stats.CurrentHealth, Stats.MaximumHealth)))
                .Where(x => x.Percent < settings.HealPartyThresholdPercent)
                .OrderBy(x => x.Percent)
                .FirstOrDefault().Member
            : null;
    }

    private async ValueTask<bool> HealAsync(Player patient)
    {
        if (player.SkillList?.Skills.Where(IsHeal).OrderByDescending(x => x.Skill!.MasterDefinition is not null).FirstOrDefault() is not { } entry
            || player.SkillList.GetAttackSkill(entry).Effect is not { } effect)
        {
            return false;
        }

        TargetedSkillDefaultPlugin.Heal(player, patient, entry, effect);
        await SkillUse.ShowAsync(player, patient, entry.Skill!, true).ConfigureAwait(false);
        return true;
    }
}
