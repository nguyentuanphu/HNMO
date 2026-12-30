// <copyright file="ItemPowerUpFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;

/// <summary>
/// Uses the rules of <see cref="ItemPowerUps"/> for stored items.
/// </summary>
/// <param name="configuration">The configuration with the option combinations.</param>
/// <param name="settings">Knows the settings of the kinds of items.</param>
public sealed class ItemPowerUpFactory(GameConfiguration configuration, IItemStatSettings settings) : IItemPowerUpFactory
{
    private const byte PetGroup = 13;
    private const short BrownPandaRingNumber = 77;
    private const short PandaPetNumber = 80;
    private const float BrownPandaPairExpAdjustment = -0.15f;

    /// <inheritdoc />
    public IReadOnlyList<ItemPowerUp> GetPowerUps(Item item, IAttributeSystem attributes)
        => item.Definition is null ? [] : ItemPowerUps.GetPowerUps(new ItemFacts(item, settings), attributes);

    /// <inheritdoc />
    public IReadOnlyList<ItemPowerUp> GetSetPowerUps(IEnumerable<Item> wornItems, IAttributeSystem attributes)
    {
        var items = wornItems.Where(x => x.Durability > 0).ToList();
        var result = ItemPowerUps.GetSetPowerUps(FindSets(items), this.FindCombinations(items), attributes);
        if (HasBrownPandaRingAndPandaPet(items))
        {
            return [.. result, new ItemPowerUp(Stats.BonusExperienceRate, new ConstantElement(BrownPandaPairExpAdjustment, AggregateType.AddRaw))];
        }

        return result;
    }

    private static bool HasBrownPandaRingAndPandaPet(List<Item> items)
    {
        var hasRing = items.Any(x => x.ItemSlot is EquipmentSlots.Ring1Slot or EquipmentSlots.Ring2Slot && x.Definition is { Group: PetGroup, Number: BrownPandaRingNumber });
        var hasPet = items.Any(x => x.ItemSlot == EquipmentSlots.PetSlot && x.Definition is { Group: PetGroup, Number: PandaPetNumber });
        return hasRing && hasPet;
    }

    private static SetBonuses<PowerUpEffect> FindSets(List<Item> items)
    {
        // The rules tell sets apart by reference, so each one is converted only once.
        var sets = new Dictionary<ItemSetGroup, ItemSet<IncreasableItemOption>>();
        var pieces = items.Where(x => x.Definition is not null).Select(x => new SetPiece<IncreasableItemOption>(
            x.Definition!,
            x.Level,
            [.. x.Definition!.PossibleItemSetGroups.Select(Convert)],
            [.. x.ItemSetGroups.Select(y => y.ItemSetGroup).OfType<ItemSetGroup>().Select(Convert)]));

        // An option without an effect still counts as one of the options which a part of a set gives.
        // Unconfirmed: that an option of a set which only has effects per level gives nothing.
        var bonuses = SetBonuses<IncreasableItemOption>.Find([.. pieces]);
        return new([.. bonuses.Options.Select(x => x.PowerUpDefinition.ToEffect()).OfType<PowerUpEffect>()], bonuses.HasCompleteArmorSet);

        ItemSet<IncreasableItemOption> Convert(ItemSetGroup set)
        {
            if (!sets.TryGetValue(set, out var result))
            {
                result = new()
                {
                    AlwaysApplies = set.AlwaysApplies,
                    CountDistinct = set.CountDistinct,
                    Size = set.Items.Count,
                    MinimumItemCount = set.MinimumItemCount,
                    SetLevel = set.SetLevel,
                    Options = [.. set.Options?.PossibleOptions.Select(x => (x.Number, x)) ?? []],
                };
                sets.Add(set, result);
            }

            return result;
        }
    }

    private static (Guid? Type, int SubType) GetKind(ItemOptionType? type, int subType) => (type?.Id, subType);

    private IEnumerable<PowerUpEffect> FindCombinations(List<Item> items)
    {
        var options = items.SelectMany(x => x.ItemOptions).Select(x => GetKind(x.ItemOption?.OptionType, x.ItemOption?.SubOptionType ?? 0)).ToList();
        foreach (var bonus in configuration.ItemOptionCombinationBonuses)
        {
            if (bonus.Bonus.ToEffect() is not { } effect)
            {
                continue;
            }

            var requirements = bonus.Requirements.Select(x => new OptionRequirement<(Guid?, int)>(GetKind(x.OptionType, x.SubOptionType), x.MinimumCount)).ToList();
            for (var i = OptionCombinations.Count(requirements, bonus.AppliesMultipleTimes, options); i > 0; i--)
            {
                yield return effect;
            }
        }
    }
}
