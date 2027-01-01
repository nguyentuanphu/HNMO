// <copyright file="Wave2Data110UpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.PlugIns;

/// <summary>
/// Brings existing 1.0.9 hosts up to date with 1.1.0 data changes:
/// Kundun, Erohim, and Medusa drop chances in <see cref="BossDropsCatalog"/>,
/// removing incompatible Harmony options from socketed items,
/// and adding missing Season 9 wing options.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("A4E7C192-8D34-4B21-9F05-3C6E81D2B409")]
public class Wave2Data110UpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "1.1.0 boss drops, socket harmony, and Season 9 wing options";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Updates Kundun, Erohim, and Medusa drop chances (unless customized), removes Harmony options from socketed items, and ensures Season 9 wings have their wing and normal options.";

    private static readonly (short MonsterNumber, double[] OldChances, double NewChance)[] BossChanceUpdates =
    [
        (275, [0.8, 0.1], 1.0),
        (295, [0.1], 1.0),
        (561, [0.1], 1088000.0 / 1079000.0),
    ];

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => false;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 31, 7, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        UpdateBossDropChances(gameConfiguration);
        RemoveHarmonyFromSocketedItems(gameConfiguration);
        UpdateSeasonNineWingOptions(gameConfiguration);
        return ValueTask.CompletedTask;
    }

    private static void UpdateBossDropChances(GameConfiguration gameConfiguration)
    {
        foreach (var (monsterNumber, oldChances, newChance) in BossChanceUpdates)
        {
            if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == monsterNumber) is not { } monster)
            {
                continue;
            }

            var boss = BossDropsCatalog.Bosses.FirstOrDefault(b => b.Monster == monsterNumber);
            if (boss is null)
            {
                continue;
            }

            var groups = monster.DropItemGroups
                .Where(g => string.Equals(g.Description.ValueInNeutralLanguage, boss.Description.ValueInNeutralLanguage, StringComparison.Ordinal))
                .ToList();
            if (groups.Count == 0)
            {
                continue;
            }

            var totalChance = groups.Sum(g => g.Chance);
            if (totalChance <= 0 || !oldChances.Any(old => Math.Abs(totalChance - old) < 1e-4))
            {
                continue;
            }

            var scale = newChance / totalChance;
            foreach (var group in groups)
            {
                group.Chance *= scale;
            }
        }
    }

    internal static void RemoveHarmonyFromSocketedItems(GameConfiguration gameConfiguration)
    {
        foreach (var item in gameConfiguration.Items)
        {
            if (item.MaximumSockets <= 0)
            {
                continue;
            }

            var harmonyOptions = item.PossibleItemOptions
                .Where(o => o.PossibleOptions.Any(po => po.OptionType == ItemOptionTypes.HarmonyOption))
                .ToList();
            foreach (var harmonyOption in harmonyOptions)
            {
                item.PossibleItemOptions.Remove(harmonyOption);
            }
        }
    }

    private static void UpdateSeasonNineWingOptions(GameConfiguration gameConfiguration)
    {
        foreach (var spec in SeasonNineOnlyItemsCatalog.Wings)
        {
            var wing = gameConfiguration.Items.FirstOrDefault(i => i.Group == 12 && i.Number == spec.Number);
            if (wing is null)
            {
                continue;
            }

            var isThirdTier = spec.WingTier >= 3;
            var wingOptionKey = isThirdTier ? nameof(ItemOptionNames.Level3rdWingOptions) : nameof(ItemOptionNames.Level2ndWingOptions);
            if (!HasOptionType(wing, ItemOptionTypes.Wing))
            {
                var wingOpt = FindOptionBySourceKey(gameConfiguration, wingOptionKey)
                    ?? FindOptionByType(gameConfiguration, ItemOptionTypes.Wing);
                if (wingOpt is not null)
                {
                    wing.PossibleItemOptions.Add(wingOpt);
                }
            }

            if (!HasOptionType(wing, ItemOptionTypes.Option))
            {
                var optionKey = spec.Number switch
                {
                    262 => nameof(ItemOptionNames.CapeOfEmperorOptions),
                    264 => nameof(ItemOptionNames.WingOfEternalOptions),
                    265 => nameof(ItemOptionNames.WingOfIllusionOptions),
                    266 or 267 or 268 => nameof(ItemOptionNames.WingOfRuinOptions),
                    _ => nameof(ItemOptionNames.WingOfStormOptions),
                };
                var opt = FindOptionBySourceKey(gameConfiguration, optionKey);
                if (opt is not null)
                {
                    wing.PossibleItemOptions.Add(opt);
                }
            }

            if (isThirdTier)
            {
                UpgradeThirdTierWingBaseValues(gameConfiguration, wing);
            }
        }
    }

    private static void UpgradeThirdTierWingBaseValues(GameConfiguration config, ItemDefinition wing)
    {
        foreach (var powerUp in wing.BasePowerUpAttributes)
        {
            if (powerUp.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.AttackDamageIncrease.Id
                && powerUp.BaseValue is { } dmgVal
                && MathF.Abs(dmgVal - 1.32f) < 1e-4f)
            {
                powerUp.BaseValue = 1.39f;
                if (powerUp.BonusPerLevelTable?.Name.SourceKey == $"LevelBonusNames/{nameof(LevelBonusNames.DamageIncrease2ndWings)}"
                    && config.ItemLevelBonusTables.FirstOrDefault(t => t.Name.SourceKey == $"LevelBonusNames/{nameof(LevelBonusNames.DamageIncrease1stAnd3rdWings)}") is { } table3)
                {
                    powerUp.BonusPerLevelTable = table3;
                }
            }
            else if (powerUp.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.DamageReceiveDecrement.Id
                && powerUp.BaseValue is { } absVal
                && MathF.Abs(absVal - 0.75f) < 1e-4f)
            {
                powerUp.BaseValue = 0.61f;
            }
            else if (powerUp.TargetAttribute?.Id == HNMO.GameLogic.Attributes.Stats.DefenseBase.Id
                && powerUp.BonusPerLevelTable?.Name.SourceKey == $"LevelBonusNames/{nameof(LevelBonusNames.DefenseBonus1stAnd2ndWings)}"
                && config.ItemLevelBonusTables.FirstOrDefault(t => t.Name.SourceKey == $"LevelBonusNames/{nameof(LevelBonusNames.DefenseBonus3rdWings)}") is { } def3)
            {
                powerUp.BonusPerLevelTable = def3;
            }
        }
    }

    private static bool HasOptionType(ItemDefinition item, ItemOptionType optionType) =>
        item.PossibleItemOptions.Any(o => o.PossibleOptions.Any(po => po.OptionType == optionType));

    private static ItemOptionDefinition? FindOptionBySourceKey(GameConfiguration config, string key) =>
        config.ItemOptions.FirstOrDefault(o => o.Name.SourceKey == $"ItemOptionNames/{key}");

    private static ItemOptionDefinition? FindOptionByType(GameConfiguration config, ItemOptionType optionType) =>
        config.ItemOptions.FirstOrDefault(o => o.PossibleOptions.Any(po => po.OptionType == optionType));
}
