// <copyright file="GameConfigurationCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Collections;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Looks for gaps in a stored configuration. An older or damaged database can have rows without their attribute or monster, or empty tables.
/// The game goes on without them, so nobody would know why something is missing.
/// </summary>
/// <remarks>The rows of a new database are checked before they are written, by the <see cref="GameTableReader"/>.</remarks>
public static class GameConfigurationCheck
{
    /// <summary>What a row makes no sense without, besides what the data model requires.</summary>
    private static readonly HashSet<(Type, string)> NeededNames =
    [
        (typeof(AttributeRelationship), nameof(AttributeRelationship.InputAttribute)),
        (typeof(Buff), nameof(Buff.MagicEffectDefinition)),
        (typeof(CharacterClass), nameof(CharacterClass.HomeMap)),
        (typeof(CombinationBonusRequirement), nameof(CombinationBonusRequirement.OptionType)),
        (typeof(ConstValueAttribute), nameof(ConstValueAttribute.Definition)),
        (typeof(DuelArea), nameof(DuelArea.FirstPlayerGate)),
        (typeof(DuelArea), nameof(DuelArea.SecondPlayerGate)),
        (typeof(DuelArea), nameof(DuelArea.SpectatorsGate)),
        (typeof(DuelConfiguration), nameof(DuelConfiguration.Exit)),
        (typeof(ItemBasePowerUpDefinition), nameof(ItemBasePowerUpDefinition.TargetAttribute)),
        (typeof(ItemOfItemSet), nameof(ItemOfItemSet.ItemDefinition)),
        (typeof(ItemOptionCombinationBonus), nameof(ItemOptionCombinationBonus.Bonus)),
        (typeof(ItemRequirementFormula), nameof(ItemRequirementFormula.Attribute)),
        (typeof(ItemStatTerms), nameof(ItemStatTerms.Attribute)),
        (typeof(JewelMix), nameof(JewelMix.MixedJewel)),
        (typeof(JewelMix), nameof(JewelMix.SingleJewel)),
        (typeof(MonsterAttribute), nameof(MonsterAttribute.AttributeDefinition)),
        (typeof(MonsterSpawnArea), nameof(MonsterSpawnArea.MonsterDefinition)),
        (typeof(PowerUpDefinition), nameof(PowerUpDefinition.TargetAttribute)),
        (typeof(QuestDefinition), nameof(QuestDefinition.QuestGiver)),
        (typeof(SkillComboStep), nameof(SkillComboStep.Skill)),
        (typeof(StatAttributeDefinition), nameof(StatAttributeDefinition.Attribute)),
    ];

    /// <summary>What no version has.</summary>
    private static readonly HashSet<(Type, string)> UnusedNames =
    [
        (typeof(GameConfiguration), nameof(GameConfiguration.GlobalAttributeCombinations)),
        (typeof(Item), nameof(Item.ItemSetGroups)),
    ];

    private static readonly string[] TextNames = ["Designation", "Name", "Caption", "Description"];

    /// <summary>What can be there without having anything: a merchant can sell nothing, and an effect can add zero.</summary>
    private static readonly HashSet<Type> EmptyTypes = [typeof(ItemStorage), typeof(PowerUpDefinitionValue)];

    /// <summary>Finds what is missing.</summary>
    /// <param name="configuration">The configuration with all its objects.</param>
    /// <returns>The gaps, in the order of the tables.</returns>
    public static IReadOnlyList<GameConfigurationGap> FindGaps(GameConfiguration configuration)
    {
        var rows = GetRows(configuration);
        var known = rows.Values.SelectMany(x => x.Select(y => y.Item)).ToHashSet(ReferenceEqualityComparer.Instance);
        var result = new List<GameConfigurationGap>();
        foreach (var table in GameTableSchema.Tables)
        {
            var found = rows[table.Type];
            if (found.Count == 0)
            {
                result.Add(new(table.Name, null, []));
                continue;
            }

            foreach (var column in table.Columns.Where(IsLink))
            {
                var isNeeded = column.IsRequired || NeededNames.Contains((table.Type, column.Name));
                var links = found.ConvertAll(x => (Row: x, Targets: GetTargets(column, x.Item).ToList()));
                var wrong = (from link in links
                             from id in link.Targets.Where(x => !known.Contains(x)).Select(x => $": there is no {x.GetId()}")
                                 .Concat(isNeeded && column.Kind == GameTableColumnKind.Reference && link.Targets.Count == 0 ? [string.Empty] : [])
                             select link.Row.Owner + Describe(table, link.Row.Item) + id).ToList();
                if (wrong.Count > 0)
                {
                    result.Add(new(table.Name, column.Name, wrong));
                }

                if (column is { Kind: GameTableColumnKind.List, IsPart: false } && !UnusedNames.Contains((table.Type, column.Name)) && links.TrueForAll(x => x.Targets.Count == 0))
                {
                    result.Add(new(table.Name, column.Name, []));
                }
            }
        }

        return result;
    }

    /// <summary>Gets everything which belongs to the configuration, with a description of its owner.</summary>
    /// <remarks>
    /// The storage makes an empty object for each identifier which it doesn't find. So something without an owner isn't stored, and neither is a part without any value.
    /// </remarks>
    private static Dictionary<Type, List<(object Item, string Owner)>> GetRows(GameConfiguration configuration)
    {
        var tables = GameTableSchema.Tables.ToDictionary(x => x.Type);
        var result = tables.Keys.ToDictionary(x => x, _ => new List<(object Item, string Owner)>());
        var open = new Queue<(object Item, GameTable Table)>([(configuration, tables[typeof(GameConfiguration)])]);
        result[typeof(GameConfiguration)].Add((configuration, string.Empty));
        while (open.TryDequeue(out var next))
        {
            var owner = next.Item == configuration ? string.Empty : Describe(next.Table, next.Item) + ", ";
            foreach (var column in next.Table.Columns.Where(x => x.IsPart))
            {
                var table = tables[column.Target];
                foreach (var part in GetTargets(column, next.Item).Where(x => column.Kind == GameTableColumnKind.List || HasValue(table, x)))
                {
                    result[table.Type].Add((part, owner));
                    open.Enqueue((part, table));
                }
            }
        }

        return result;
    }

    private static bool IsLink(GameTableColumn column) => column.Kind is GameTableColumnKind.Reference or GameTableColumnKind.List;

    private static IEnumerable<object> GetTargets(GameTableColumn column, object item)
        => column.Property.GetValue(item) is not { } value ? [] : column.Kind == GameTableColumnKind.List ? ((IEnumerable)value).OfType<object>() : [value];

    private static bool HasValue(GameTable table, object item)
        => EmptyTypes.Contains(table.Type) || table.Columns.Any(x => IsLink(x)
            ? GetTargets(x, item).Any()
            : x.Property.GetValue(item) switch
            {
                null => false,
                string or LocalizedString => !string.IsNullOrEmpty(x.Property.GetValue(item)!.ToString()),
                ValueType value => !value.Equals(Activator.CreateInstance(value.GetType())),
                _ => true,
            });

    /// <summary>Describes a row so that a person can find it: with its number and its English name, if it has them.</summary>
    private static string Describe(GameTable table, object item)
    {
        var number = table.Type.GetProperty("Number")?.GetValue(item);
        var text = TextNames.Select(x => table.Type.GetProperty(x)?.GetValue(item)).FirstOrDefault(x => x is string or LocalizedString) switch
        {
            string value => value,
            LocalizedString value => value.ValueInNeutralLanguage,
            _ => null,
        };
        return $"{table.Name}{(number is null ? null : $" {number}")}{(string.IsNullOrEmpty(text) ? null : $" \"{text}\"")} ({item.GetId()})";
    }
}
