// <copyright file="PowerUpConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Converts the effects of items into the form which the rules use.
/// </summary>
internal static class PowerUpConverter
{
    /// <summary>Converts an effect.</summary>
    /// <param name="definition">The stored effect.</param>
    /// <returns>The effect; <c>null</c> if it has no attribute or no boost.</returns>
    /// <remarks>Unconfirmed: that <see cref="PowerUpDefinitionValue.MaximumValue"/> doesn't count for items.</remarks>
    public static PowerUpEffect? ToEffect(this PowerUpDefinition? definition)
    {
        return definition is { TargetAttribute: { } target, Boost: { } boost }
            ? new(target, boost.ConstantValue?.Value ?? 0, boost.ConstantValue?.AggregateType ?? default) { RelatedValues = [.. boost.RelatedValues] }
            : null;
    }

    /// <summary>Converts an option of an item.</summary>
    /// <param name="link">The option with its level.</param>
    /// <returns>The option.</returns>
    public static PowerUpOption ToPowerUpOption(this ItemOptionLink link)
    {
        var kind = link.ItemOption.GetKind() switch
        {
            ItemOptionKind.Option => PowerUpOptionKind.Normal,
            ItemOptionKind.Excellent => PowerUpOptionKind.Excellent,
            ItemOptionKind.AncientBonus => PowerUpOptionKind.AncientBonus,
            _ => PowerUpOptionKind.Other,
        };
        return new(kind, link.Level, link.ItemOption?.PowerUpDefinition.ToEffect())
        {
            FollowsItemLevel = link.ItemOption?.LevelType == LevelType.ItemLevel,
            Levels = [.. link.ItemOption?.LevelDependentOptions.Select(ToEffect) ?? []],
        };
    }

    private static OptionEffectOfLevel<PowerUpEffect> ToEffect(ItemOptionOfLevel level)
    {
        var effect = level.PowerUpDefinition.ToEffect();

        // A level whose effect has no boost gives nothing. It must not fall back to the effect of the option.
        var isEmpty = level.PowerUpDefinition is not null && effect is null;
        return new(level.Level, isEmpty ? int.MaxValue : level.RequiredItemLevel, effect);
    }
}
