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
/// As before, the healing costs nothing, needs nothing, and also works in the safe zone or while the character is stunned. In each step the
/// character only does one thing for itself, a healing before a potion, and one for its party. Unconfirmed: only what is in the bag is drunk.
/// </remarks>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
public sealed class HealingHandler(OfflinePlayer player, IMuHelperSettings? config)
{
    private const byte PotionGroup = 14;
    private const short HealSkill = 26;
    private const int ManaPotionThresholdPercent = 30;

    private static readonly TimeSpan PotionCooldown = TimeSpan.FromSeconds(1.5);

    /// <summary>The numbers of the potions, the best one first.</summary>
    private static readonly short[] HealthPotions = [3, 2, 1, 0];
    private static readonly short[] ManaPotions = [6, 5, 4];

    private readonly ItemConsumeAction _action = new();
    private DateTime _nextHealthPotion;
    private DateTime _nextManaPotion;

    /// <summary>Drinks and heals if it's needed.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PerformHealthRecoveryAsync()
    {
        if (config is null || !player.IsAlive)
        {
            return;
        }

        await this.HelpItselfAsync(config).ConfigureAwait(false);
        if (this.FindPatient(config) is { } patient)
        {
            await this.HealAsync(patient).ConfigureAwait(false);
        }
    }

    private static float GetPercent(Player who, AttributeDefinition current, AttributeDefinition maximum)
        => who.Attributes is { } attributes ? attributes[current] * 100 / Math.Max(1, attributes[maximum]) : 100;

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

    private async ValueTask HelpItselfAsync(IMuHelperSettings settings)
    {
        var health = GetPercent(player, Stats.CurrentHealth, Stats.MaximumHealth);
        if (settings.AutoHeal && health <= settings.HealThresholdPercent && await this.HealAsync(player).ConfigureAwait(false))
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        if (settings.UseHealPotion && health <= settings.PotionThresholdPercent)
        {
            if (now >= this._nextHealthPotion && await this.DrinkAsync(HealthPotions).ConfigureAwait(false))
            {
                this._nextHealthPotion = now + PotionCooldown;
            }

            return;
        }

        if (settings.UseManaPotion
            && now >= this._nextManaPotion
            && GetPercent(player, Stats.CurrentMana, Stats.MaximumMana) <= ManaPotionThresholdPercent
            && await this.DrinkAsync(ManaPotions).ConfigureAwait(false))
        {
            this._nextManaPotion = now + PotionCooldown;
        }
    }

    /// <summary>Finds the member of the party with the least health.</summary>
    private Player? FindPatient(IMuHelperSettings settings)
        => settings is { SupportParty: true, AutoHealParty: true }
            ? OfflineParty.GetMembersInRange(player, settings.HuntingRange)
                .Select(x => (Member: x, Percent: GetPercent(x, Stats.CurrentHealth, Stats.MaximumHealth)))
                .Where(x => x.Percent <= settings.HealPartyThresholdPercent)
                .OrderBy(x => x.Percent)
                .FirstOrDefault().Member
            : null;

    private async ValueTask<bool> HealAsync(Player patient)
    {
        if (BestSkill.Find(player, HealSkill) is not { } entry
            || player.SkillList!.GetAttackSkill(entry).Effect is not { } effect)
        {
            return false;
        }

        TargetedSkillDefaultPlugin.Heal(player, patient, entry, effect);
        await SkillUse.ShowAsync(player, patient, entry.Skill!, true).ConfigureAwait(false);
        return true;
    }
}
