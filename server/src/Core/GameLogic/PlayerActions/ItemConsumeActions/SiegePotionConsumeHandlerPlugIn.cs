// <copyright file="SiegePotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Siege Potion (14:7): level 0 grants Bless Potion (+20% damage), level 1 grants Soul Potion (+20 attack speed).</summary>
[Guid("B2200010-4E12-4F55-9A11-000000000007")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SiegePotionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.SiegePotionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SiegePotionConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <summary>Effect number used for Bless Potion (level 0).</summary>
    public const short BlessPotionEffectNumber = 7;

    /// <summary>Effect number used for Soul Potion (level 1).</summary>
    public const short SoulPotionEffectNumber = 8;

    /// <summary>Effect duration applied by Siege Potions.</summary>
    public static readonly TimeSpan BuffDuration = TimeSpan.FromSeconds(60);

    /// <inheritdoc />
    public override ItemIdentifier Key => new(7, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || player.MagicEffectList is not { } effects)
        {
            return false;
        }

        var isSoul = item.Level >= 1;
        var effectNumber = isSoul ? SoulPotionEffectNumber : BlessPotionEffectNumber;
        var def = player.GameContext.Configuration.MagicEffects.FirstOrDefault(e => e.Number == effectNumber)
            ?? new Persistence.BasicModel.MagicEffectDefinition
            {
                Number = effectNumber,
                StopByDeath = true,
                Name = isSoul ? "Potion of Soul" : "Potion of Bless",
            };

        var powerUp = isSoul
            ? new EffectPowerUp(Stats.AttackSpeedAny, new ConstantElement(20f, AggregateType.AddRaw))
            : new EffectPowerUp(Stats.FinalDamageBonus, new ConstantElement(0.20f, AggregateType.AddRaw));

        await effects.AddEffectAsync(new MagicEffect(def, BuffDuration, [powerUp])).ConfigureAwait(false);
        return true;
    }
}
