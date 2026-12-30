// <copyright file="PlugInSettingsRepair.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Logging;

/// <summary>
/// Repairs empty or unresolved plug-in configuration references on startup once game data is loaded,
/// without overwriting valid host-customized settings.
/// </summary>
internal static class PlugInSettingsRepair
{
    /// <summary>Inspects and repairs eligible plug-in configuration rows, persisting changes if any were repaired.</summary>
    /// <param name="configuration">The loaded game configuration.</param>
    /// <param name="dataSource">The data source providing the configuration and object lookups.</param>
    /// <param name="plugInManager">The plug-in manager with known plug-in types and reference handler.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of repaired plug-in rows.</returns>
    public static async Task<int> RepairAsync(
        GameConfiguration configuration,
        IDataSource<GameConfiguration> dataSource,
        PlugInManager plugInManager,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(plugInManager);
        ArgumentNullException.ThrowIfNull(logger);

        if (configuration.Monsters.Count == 0 && configuration.Items.Count == 0 && configuration.Maps.Count == 0)
        {
            return 0;
        }

        var knownTypes = plugInManager.KnownPlugInTypes.ToDictionary(x => x.GUID);
        var localIds = BuildKnownObjectIds(configuration);
        var referenceHandler = plugInManager.CustomConfigReferenceHandler;
        var repaired = new List<string>();

        foreach (var row in configuration.PlugInConfigurations)
        {
            if (!knownTypes.TryGetValue(row.TypeId, out var type))
            {
                continue;
            }

            if (TryRepairRow(row, type, configuration, id => HasObject(id, dataSource, localIds), referenceHandler))
            {
                repaired.Add(type.Name);
            }
        }

        if (repaired.Count == 0)
        {
            return 0;
        }

        try
        {
            var context = await dataSource.GetContextAsync(cancellationToken).ConfigureAwait(false);
            if (!await context.SaveChangesAsync().ConfigureAwait(false))
            {
                logger.LogWarning("Repaired {Count} plug-in configuration(s) in memory, but changes could not be saved.", repaired.Count);
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Repaired {Count} plug-in configuration(s) in memory, but the data source could not persist them.", repaired.Count);
        }

        logger.LogInformation("Repaired {Count} empty or unresolved plug-in configuration(s): {PlugIns}.", repaired.Count, string.Join(", ", repaired));
        return repaired.Count;
    }

    private static bool TryRepairRow(
        PlugInConfiguration row,
        Type type,
        GameConfiguration configuration,
        Func<Guid, bool> hasObject,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        var previous = row.CustomConfiguration;
        var hasUnresolvedRef = HasUnresolvedReference(previous, hasObject);
        object? updated = null;

        if (type == typeof(CrywolfPlugIn))
        {
            updated = RepairCrywolf(row, hasUnresolvedRef, referenceHandler);
        }
        else if (type == typeof(DoppelgangerFeaturePlugIn))
        {
            updated = RepairDoppelganger(row, configuration, hasUnresolvedRef, referenceHandler);
        }
        else if (type.IsSubclassOf(typeof(NpcTalkPlugInBase)) && !type.IsAbstract)
        {
            updated = RepairNpcTalk(row, type, configuration, hasUnresolvedRef, referenceHandler);
        }
        else if (type == typeof(BufferNpcPlugIn))
        {
            updated = RepairBufferNpc(row, hasUnresolvedRef, referenceHandler);
        }
        else if (type == typeof(TeleportNpcPlugIn))
        {
            updated = RepairTeleportNpc(row, hasUnresolvedRef, referenceHandler);
        }
        else if (type == typeof(BlessJewelConsumeHandlerPlugIn))
        {
            updated = RepairBlessJewel(row, configuration, hasUnresolvedRef, referenceHandler);
        }
        else if (type == typeof(PlayerShopCurrenciesFeaturePlugIn))
        {
            updated = RepairShopCurrencies(row, configuration, hasUnresolvedRef, referenceHandler);
        }

        if (updated is null)
        {
            return false;
        }

        row.SetConfiguration(updated, referenceHandler);
        if (string.Equals(previous, row.CustomConfiguration, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private static CrywolfEventDefinition? RepairCrywolf(
        PlugInConfiguration row,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        var defaults = CrywolfEventDefinition.CreateDefault();
        var current = hasUnresolvedRef ? null : TryDeserialize<CrywolfEventDefinition>(row, referenceHandler);
        if (current is null)
        {
            return defaults;
        }

        var changed = false;
        if (current.StartDays is not { Count: > 0 })
        {
            current.StartDays = defaults.StartDays;
            changed = true;
        }

        if (current.StartTimes is not { Count: > 0 })
        {
            current.StartTimes = defaults.StartTimes;
            changed = true;
        }

        if (current.AltarNumbers is not { Count: > 0 } || current.AltarNumbers.All(x => x <= 0))
        {
            current.AltarNumbers = defaults.AltarNumbers;
            changed = true;
        }

        if (current.AlwaysVisibleNpcNumbers is not { Count: > 0 } || current.AlwaysVisibleNpcNumbers.All(x => x <= 0))
        {
            current.AlwaysVisibleNpcNumbers = defaults.AlwaysVisibleNpcNumbers;
            changed = true;
        }

        if (current.StatueNumber <= 0)
        {
            current.StatueNumber = defaults.StatueNumber;
            changed = true;
        }

        if (current.DarkElfNumber <= 0)
        {
            current.DarkElfNumber = defaults.DarkElfNumber;
            changed = true;
        }

        if (current.MonsterGroups is not { Count: > 0 })
        {
            current.MonsterGroups = defaults.MonsterGroups;
            changed = true;
        }

        if (current.MonsterScores is not { Count: > 0 })
        {
            current.MonsterScores = defaults.MonsterScores;
            changed = true;
        }

        if (current.RankScores is not { Count: > 0 })
        {
            current.RankScores = defaults.RankScores;
            changed = true;
        }

        if (current.RankExperience is not { Count: > 0 })
        {
            current.RankExperience = defaults.RankExperience;
            changed = true;
        }

        if (current.ContractCharacterClassNumbers is not { Count: > 0 })
        {
            current.ContractCharacterClassNumbers = defaults.ContractCharacterClassNumbers;
            changed = true;
        }

        if (current.Ballistas is not { Count: > 0 })
        {
            current.Ballistas = defaults.Ballistas;
            changed = true;
        }

        if (current.MonsterSkills is not { Count: > 0 })
        {
            current.MonsterSkills = defaults.MonsterSkills;
            changed = true;
        }

        if (current.PenaltyJewels is not { Count: > 0 })
        {
            current.PenaltyJewels = defaults.PenaltyJewels;
            changed = true;
        }

        return changed ? current : null;
    }

    private static DoppelgangerEventDefinition? RepairDoppelganger(
        PlugInConfiguration row,
        GameConfiguration configuration,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        if (configuration.Monsters.Count == 0)
        {
            return null;
        }

        var current = hasUnresolvedRef ? null : TryDeserialize<DoppelgangerEventDefinition>(row, referenceHandler);
        var isEmpty = current is null
            || (current.HerdMonsters.Count == 0
                && current.AlwaysAttackingMonsters.Count == 0
                && current.IceWalker is null
                && current.InterimChestMonsters.Count == 0
                && current.InterimRewardChest is null
                && current.Larva is null
                && current.FinalRewardChest is null);
        if (!isEmpty)
        {
            return null;
        }

        var defaults = DoppelgangerDefaults.Create(configuration.Monsters);
        var hasAnyResolved = defaults.HerdMonsters.Count > 0
            || defaults.AlwaysAttackingMonsters.Count > 0
            || defaults.IceWalker is not null
            || defaults.InterimChestMonsters.Count > 0
            || defaults.InterimRewardChest is not null
            || defaults.Larva is not null
            || defaults.FinalRewardChest is not null;
        return hasAnyResolved ? defaults : null;
    }

    private static NpcTalkPlugInConfiguration? RepairNpcTalk(
        PlugInConfiguration row,
        Type type,
        GameConfiguration configuration,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        if (configuration.Monsters.Count == 0)
        {
            return null;
        }

        var instance = Activator.CreateInstance(type) as NpcTalkPlugInBase;
        if (instance?.GetDefaultNpcNumber() is not { } npcNumber)
        {
            return null;
        }

        var current = hasUnresolvedRef ? null : TryDeserialize<NpcTalkPlugInConfiguration>(row, referenceHandler);
        if (current?.Npc is { Number: > 0 })
        {
            return null;
        }

        var npc = configuration.Monsters.FirstOrDefault(x => x.Number == npcNumber);
        return npc is null ? null : new NpcTalkPlugInConfiguration { Npc = npc };
    }

    private static BufferNpcConfiguration? RepairBufferNpc(
        PlugInConfiguration row,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        var defaults = new BufferNpcConfiguration();
        var current = hasUnresolvedRef ? null : TryDeserialize<BufferNpcConfiguration>(row, referenceHandler);
        if (current is null)
        {
            return defaults;
        }

        if (current.NpcNumbers is not { Count: > 0 } || current.NpcNumbers.All(x => x <= 0))
        {
            current.NpcNumbers = defaults.NpcNumbers;
            return current;
        }

        return null;
    }

    private static TeleportNpcConfiguration? RepairTeleportNpc(
        PlugInConfiguration row,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        var defaults = new TeleportNpcConfiguration();
        var current = hasUnresolvedRef ? null : TryDeserialize<TeleportNpcConfiguration>(row, referenceHandler);
        if (current is null)
        {
            return defaults;
        }

        var changed = false;
        if (current.NpcNumbers is not { Count: > 0 } || current.NpcNumbers.All(x => x <= 0))
        {
            current.NpcNumbers = defaults.NpcNumbers;
            changed = true;
        }

        if (current.Destinations is not { Count: > 0 })
        {
            current.Destinations = defaults.Destinations;
            changed = true;
        }

        return changed ? current : null;
    }

    private static BlessJewelConsumeHandlerPlugInConfiguration? RepairBlessJewel(
        PlugInConfiguration row,
        GameConfiguration configuration,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        if (configuration.Items.Count == 0)
        {
            return null;
        }

        var current = hasUnresolvedRef ? null : TryDeserialize<BlessJewelConsumeHandlerPlugInConfiguration>(row, referenceHandler);
        if (current?.RepairTargetItems is { Count: > 0 })
        {
            return null;
        }

        var target = FindItems(configuration, (ItemGroups.Misc1, 37));
        if (target.Count == 0)
        {
            return null;
        }

        current ??= new BlessJewelConsumeHandlerPlugInConfiguration { SuccessRatePercentage = 100, MaximumLevel = 5 };
        current.RepairTargetItems = target;
        return current;
    }

    private static PlayerShopCurrenciesConfiguration? RepairShopCurrencies(
        PlugInConfiguration row,
        GameConfiguration configuration,
        bool hasUnresolvedRef,
        System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
    {
        if (configuration.Items.Count == 0)
        {
            return null;
        }

        var current = hasUnresolvedRef ? null : TryDeserialize<PlayerShopCurrenciesConfiguration>(row, referenceHandler);
        if (current?.PriceItems is { Count: > 0 })
        {
            return null;
        }

        var items = FindItems(configuration, (ItemGroups.Misc2, 13), (ItemGroups.Misc2, 14), (ItemGroups.Orbs, 15), (ItemGroups.Misc2, 22), (ItemGroups.Misc2, 16));
        if (items.Count == 0)
        {
            return null;
        }

        current ??= new PlayerShopCurrenciesConfiguration();
        current.PriceItems = items;
        return current;
    }

    private static List<ItemDefinition> FindItems(GameConfiguration configuration, params (ItemGroups Group, short Number)[] kinds)
        => [.. kinds.Select(x => configuration.Items.FirstOrDefault(y => y.Group == (byte)x.Group && y.Number == x.Number)).OfType<ItemDefinition>()];

    private static T? TryDeserialize<T>(PlugInConfiguration row, System.Text.Json.Serialization.ReferenceHandler? referenceHandler)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(row.CustomConfiguration))
        {
            return null;
        }

        try
        {
            return row.GetConfiguration<T>(referenceHandler);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or NotSupportedException)
        {
            return null;
        }
    }

    private static HashSet<Guid> BuildKnownObjectIds(GameConfiguration configuration)
    {
        var ids = new HashSet<Guid>();
        foreach (var monster in configuration.Monsters)
        {
            var id = monster.GetId();
            if (id != Guid.Empty)
            {
                ids.Add(id);
            }
        }

        foreach (var item in configuration.Items)
        {
            var id = item.GetId();
            if (id != Guid.Empty)
            {
                ids.Add(id);
            }
        }

        foreach (var map in configuration.Maps)
        {
            var id = map.GetId();
            if (id != Guid.Empty)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private static bool HasObject(Guid id, IDataSource<GameConfiguration> dataSource, HashSet<Guid> localIds)
        => id != Guid.Empty && (dataSource.Get(id) is not null || localIds.Contains(id));

    private static bool HasUnresolvedReference(string? json, Func<Guid, bool> hasObject)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }

        return Visit(root);

        bool Visit(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                if (obj.TryGetPropertyValue("$ref", out var refNode) && refNode is not null)
                {
                    if (!Guid.TryParse(refNode.ToString(), out var id) || !hasObject(id))
                    {
                        return true;
                    }
                }

                foreach (var child in obj)
                {
                    if (Visit(child.Value))
                    {
                        return true;
                    }
                }
            }
            else if (node is JsonArray array)
            {
                foreach (var item in array)
                {
                    if (Visit(item))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
