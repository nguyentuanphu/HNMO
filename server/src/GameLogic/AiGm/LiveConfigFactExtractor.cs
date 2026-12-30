// <copyright file="LiveConfigFactExtractor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AiGm;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Resets;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Extracts authoritative live server configuration facts from <see cref="GameConfiguration"/>
/// and its associated plugin configurations without relying on static wiki guesses.
/// </summary>
public static class LiveConfigFactExtractor
{
    private const byte ElfSkillOrbGroup = 12;

    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi");

    /// <summary>
    /// Extracts a <see cref="LiveConfigFactSnapshot"/> from <paramref name="configuration"/>.
    /// </summary>
    /// <param name="configuration">The live game configuration.</param>
    /// <param name="resetConfiguration">Optional explicit reset configuration override (if omitted, extracted from plugin configurations).</param>
    /// <param name="rateTuningConfiguration">Optional explicit rate tuning configuration override (if omitted, extracted from plugin configurations).</param>
    /// <param name="extractedAtUtc">Optional timestamp for deterministic testing.</param>
    /// <returns>A grounded <see cref="LiveConfigFactSnapshot"/>.</returns>
    public static LiveConfigFactSnapshot Extract(
        GameConfiguration configuration,
        ResetConfiguration? resetConfiguration = null,
        RateTuningConfiguration? rateTuningConfiguration = null,
        DateTimeOffset? extractedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return new LiveConfigFactSnapshot
        {
            ExperienceRate = configuration.ExperienceRate,
            MasterExperienceRate = configuration.MasterExperienceRate,
            MaximumLevel = configuration.MaximumLevel,
            MaximumMasterLevel = configuration.MaximumMasterLevel,
            Reset = ExtractResetFacts(configuration, resetConfiguration),
            DropAndJewels = ExtractDropAndJewelFacts(configuration, rateTuningConfiguration),
            CashShop = ExtractCashShopFacts(configuration.CashShopConfiguration),
            Merchants = ExtractMerchantFacts(configuration),
            ExtractedAtUtc = extractedAtUtc ?? DateTimeOffset.UtcNow,
        };
    }

    private static ResetFactSnapshot? ExtractResetFacts(
        GameConfiguration configuration,
        ResetConfiguration? explicitResetConfig)
    {
        if (explicitResetConfig is not null)
        {
            return MapResetConfig(explicitResetConfig, isEnabled: true);
        }

        var plugInConfig = FindPlugInConfiguration(configuration, typeof(ResetFeaturePlugIn).GUID);
        if (plugInConfig is null)
        {
            return null;
        }

        if (!plugInConfig.IsActive)
        {
            return new ResetFactSnapshot { IsEnabled = false };
        }

        var parsed = DeserializeCustomConfig<ResetConfiguration>(plugInConfig) ?? new ResetConfiguration();
        return MapResetConfig(parsed, isEnabled: true);
    }

    private static ResetFactSnapshot MapResetConfig(ResetConfiguration config, bool isEnabled) => new()
    {
        IsEnabled = isEnabled,
        RequiredLevel = config.RequiredLevel,
        LevelAfterReset = config.LevelAfterReset,
        RequiredZen = config.RequiredMoney,
        MultiplyZenByResetCount = config.MultiplyRequiredMoneyByResetCount,
        PointsPerReset = config.PointsPerReset,
        MultiplyPointsByResetCount = config.MultiplyPointsByResetCount,
        ClearStats = config.ResetStats,
        ResetLimit = config.ResetLimit,
    };

    private static DropAndJewelFactSnapshot? ExtractDropAndJewelFacts(
        GameConfiguration configuration,
        RateTuningConfiguration? explicitRateTuning)
    {
        var dropGroups = configuration.DropItemGroups;
        double? baseItemDropChance = null;
        double? jewelDropChance = null;

        if (dropGroups is { Count: > 0 })
        {
            var baseChances = dropGroups
                .Where(g => g.ItemType != SpecialItemType.Money && g.ItemType != SpecialItemType.Jewel && g.Chance > 0)
                .Select(g => g.Chance)
                .ToList();
            if (baseChances.Count > 0)
            {
                baseItemDropChance = baseChances.Max();
            }

            var jewelChances = dropGroups
                .Where(g => g.ItemType == SpecialItemType.Jewel && g.Chance > 0)
                .Select(g => g.Chance)
                .ToList();
            if (jewelChances.Count > 0)
            {
                jewelDropChance = jewelChances.Max();
            }
        }

        var rateTuning = explicitRateTuning;
        var rateTuningActive = explicitRateTuning?.Enabled ?? false;

        if (rateTuning is null)
        {
            var plugInConfig = FindPlugInConfiguration(configuration, typeof(RateTuningPlugIn).GUID);
            if (plugInConfig is { IsActive: true })
            {
                rateTuning = DeserializeCustomConfig<RateTuningConfiguration>(plugInConfig);
                rateTuningActive = rateTuning?.Enabled ?? false;
            }
        }

        if (baseItemDropChance is null && jewelDropChance is null && !rateTuningActive)
        {
            return null;
        }

        return new DropAndJewelFactSnapshot
        {
            BaseItemDropChance = baseItemDropChance,
            JewelDropChance = jewelDropChance,
            RateTuningEnabled = rateTuningActive,
            OverrideSoulRates = rateTuningActive && rateTuning!.OverrideSoulRates,
            SoulSuccessRatePercent = rateTuningActive && rateTuning!.OverrideSoulRates
                ? Math.Clamp(rateTuning.SoulSuccessRatePercent, 0, 100)
                : null,
            SoulLuckBonusPercent = rateTuningActive && rateTuning!.OverrideSoulRates
                ? Math.Clamp(rateTuning.SoulLuckBonusPercent, 0, 100)
                : null,
            OverrideLifeRate = rateTuningActive && rateTuning!.OverrideLifeRate,
            LifeSuccessRatePercent = rateTuningActive && rateTuning!.OverrideLifeRate
                ? Math.Clamp(rateTuning.LifeSuccessRatePercent, 0, 100)
                : null,
            MaxLifeOptionLevel = rateTuningActive
                ? Math.Clamp(rateTuning!.MaxLifeOptionLevel, 1, 7)
                : null,
            ZenDropMultiplierPercent = rateTuningActive
                ? rateTuning!.ZenDropMultiplierPercent
                : null,
        };
    }

    private static CashShopFactSnapshot ExtractCashShopFacts(CashShopConfiguration? cashShop)
    {
        if (cashShop is null)
        {
            return new CashShopFactSnapshot
            {
                IsEnabled = false,
                PackageCount = 0,
                CurrencyNames = [],
            };
        }

        var packages = cashShop.Packages ?? [];
        var forSalePackages = packages.Where(p => p.IsForSale).ToList();
        var effectivePackages = forSalePackages.Count > 0 ? forSalePackages : packages.ToList();

        var currencies = effectivePackages
            .Select(p => p.CoinType.ToDisplayName())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        return new CashShopFactSnapshot
        {
            IsEnabled = true,
            PackageCount = effectivePackages.Count,
            CurrencyNames = currencies,
        };
    }

    private static IReadOnlyList<MerchantNpcFact> ExtractMerchantFacts(GameConfiguration configuration)
    {
        if (configuration.Maps is not { Count: > 0 } maps)
        {
            return [];
        }

        var merchants = new List<MerchantNpcFact>();

        foreach (var map in maps.Where(m => m.IsActive))
        {
            if (map.MonsterSpawns is not { Count: > 0 } spawns)
            {
                continue;
            }

            foreach (var spawn in spawns)
            {
                if (spawn.MonsterDefinition is not { IsActive: true } npc)
                {
                    continue;
                }

                if (npc.MerchantStore?.Items is not { Count: > 0 } storeItems)
                {
                    continue;
                }

                var items = storeItems
                    .Where(item => item.Definition is { IsActive: true })
                    .Select(item =>
                    {
                        var def = item.Definition!;
                        return new MerchantItemFact
                        {
                            Group = def.Group,
                            Number = def.Number,
                            NameEn = GetLocalizedName(def.Name, EnglishCulture),
                            NameVi = GetLocalizedName(def.Name, VietnameseCulture),
                            ItemLevel = item.Level,
                        };
                    })
                    .OrderBy(i => i.Group)
                    .ThenBy(i => i.Number)
                    .ThenBy(i => i.ItemLevel)
                    .ToList();

                if (items.Count == 0)
                {
                    continue;
                }

                var elfOrbs = items.Where(i => i.Group == ElfSkillOrbGroup).ToList();
                var x = spawn.X2 > spawn.X1 ? (byte)((spawn.X1 + spawn.X2) / 2) : spawn.X1;
                var y = spawn.Y2 > spawn.Y1 ? (byte)((spawn.Y1 + spawn.Y2) / 2) : spawn.Y1;

                merchants.Add(new MerchantNpcFact
                {
                    MonsterNumber = npc.Number,
                    NpcNameEn = GetLocalizedName(npc.Designation, EnglishCulture),
                    NpcNameVi = GetLocalizedName(npc.Designation, VietnameseCulture),
                    MapNumber = map.Number,
                    MapNameEn = GetLocalizedName(map.Name, EnglishCulture),
                    MapNameVi = GetLocalizedName(map.Name, VietnameseCulture),
                    X = x,
                    Y = y,
                    Items = items,
                    ElfSkillOrbs = elfOrbs,
                });
            }
        }

        return merchants
            .OrderBy(m => m.MapNumber)
            .ThenBy(m => m.NpcNameEn, StringComparer.Ordinal)
            .ThenBy(m => m.X)
            .ThenBy(m => m.Y)
            .ToList();
    }

    private static PlugInConfiguration? FindPlugInConfiguration(GameConfiguration configuration, Guid typeId)
    {
        return configuration.PlugInConfigurations?
            .FirstOrDefault(p => p.TypeId == typeId);
    }

    private static T? DeserializeCustomConfig<T>(PlugInConfiguration plugInConfiguration)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(plugInConfiguration.CustomConfiguration))
        {
            return null;
        }

        try
        {
            return plugInConfiguration.GetConfiguration<T>(referenceHandler: null);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string GetLocalizedName(LocalizedString localized, CultureInfo culture)
    {
        var value = localized.GetTranslation(culture) ?? localized.ValueInNeutralLanguage;
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
    }
}
