// <copyright file="WebsiteItemGuideCatalogue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;

/// <summary>Indexes active definitions once and projects bounded, settings-backed guides for public visitors.</summary>
public sealed class WebsiteItemGuideCatalogue
{
    private const int PageSize = 24;
    private const int MaximumQueryLength = 64;
    private const int MaximumSources = 24;
    private const int MaximumDetails = 16;
    private const int FullPercentage = 100;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");
    private readonly GameConfiguration _configuration;
    private readonly bool _boxesEnabled;
    private readonly ItemDefinition[] _items;
    private readonly ILookup<int, ItemDefinition> _groups;
    private readonly GameMapDefinition[] _maps;
    private readonly (GameMapDefinition Map, MonsterDefinition Monster, int? Level)[] _spawned;
    private readonly Recipe[] _mixes;
    private readonly ILookup<(byte Group, short Number), BoxInput> _boxInputs;

    /// <summary>Initializes a short-lived catalogue of currently active items and spawned monsters and NPCs.</summary>
    /// <param name="configuration">The loaded game definitions.</param>
    /// <param name="maps">The maps hosted by the selected server.</param>
    /// <param name="boxesEnabled">Whether the box-drop plug-in is active.</param>
    public WebsiteItemGuideCatalogue(GameConfiguration configuration, IEnumerable<GameMapDefinition> maps, bool boxesEnabled)
    {
        this._configuration = configuration;
        this._boxesEnabled = boxesEnabled;
        this._items = configuration.Items.Where(item => item.IsActive && item.Number >= 0).OrderBy(item => item.Group).ThenBy(item => item.Number)
            .DistinctBy(item => (item.Group, item.Number)).ToArray();
        this._groups = this._items.ToLookup(item => (int)item.Group);
        this._maps = maps.Where(map => map.IsActive).OrderBy(map => map.Number).ToArray();
        this._spawned = this._maps.SelectMany(map => map.MonsterSpawns
            .Where(spawn => spawn.Quantity > 0 && spawn.MonsterDefinition is { IsActive: true })
            .Select(spawn => (Map: map, Monster: spawn.MonsterDefinition!, Level: MonsterLevel(spawn.MonsterDefinition!))))
            .DistinctBy(row => (row.Map.Number, row.Monster.Number)).ToArray();
        this._mixes = this._spawned.GroupBy(row => row.Monster.Number).OrderBy(group => group.Key).SelectMany(group =>
        {
            var npc = group.First().Monster;
            var locations = group.Select(row => Name(row.Map.Name)).Distinct().Take(MaximumDetails).ToArray();
            return npc.ItemCraftings.OrderBy(mix => mix.Number).Select(mix => new Recipe(npc, locations, mix));
        }).ToArray();
        var boxes = boxesEnabled ? this._items.SelectMany(box => box.DropItems.Where(HasConfiguredChance)
            .SelectMany(pool => pool.PossibleItems.Where(item => item.IsActive).Select(item => new BoxInput((item.Group, item.Number), box, pool.SourceItemLevel)))) : [];
        this._boxInputs = boxes.DistinctBy(row => (row.Target, row.Box.Group, row.Box.Number, row.Level)).ToLookup(row => row.Target);
    }

    /// <summary>Reads an item list and a mix list alongside the requested current definitions.</summary>
    /// <param name="group">An optional active group.</param>
    /// <param name="page">The item page.</param>
    /// <param name="number">An optional exact item number within the group.</param>
    /// <param name="mixPage">The mix page.</param>
    /// <param name="mixIndex">An optional exact recipe index.</param>
    /// <returns>The catalogue response or null for an unknown requested definition.</returns>
    public object? Read(int? group, int page, int? number, int mixPage, int? mixIndex, string? q = null, int pageSize = PageSize)
    {
        var effectivePageSize = Math.Clamp(pageSize, 1, PageSize);
        var query = q?.Trim();
        if (query is { Length: > MaximumQueryLength })
        {
            return null;
        }

        var groups = this._groups.Select(rows => rows.Key).ToArray();
        if (group.HasValue && !this._groups.Contains(group.Value))
        {
            return null;
        }

        var hasQuery = !string.IsNullOrEmpty(query);
        var selectedGroup = hasQuery ? group : (group ?? (groups.Length > 0 ? groups[0] : (int?)null));
        var items = hasQuery
            ? (selectedGroup is { } gk ? this._groups[gk] : this._items)
                .Where(candidate => MatchesName(candidate.Name, query!))
                .ToArray()
            : (selectedGroup is { } key ? this._groups[key].ToArray() : []);
        var itemIndex = number is { } requestedNumber ? Array.FindIndex(items, candidate => candidate.Number == requestedNumber && (!group.HasValue || candidate.Group == group.Value)) : -1;
        if ((number.HasValue && itemIndex < 0) || (mixIndex is { } index && (index < 0 || index >= this._mixes.Length)))
        {
            return null;
        }

        var itemPage = itemIndex >= 0 ? (itemIndex / effectivePageSize) + 1 : ClampPage(page, items.Length, effectivePageSize);
        var currentMixPage = mixIndex is { } requestedMix ? (requestedMix / effectivePageSize) + 1 : ClampPage(mixPage, this._mixes.Length, effectivePageSize);
        var itemOffset = (itemPage - 1) * effectivePageSize;
        var mixOffset = (currentMixPage - 1) * effectivePageSize;
        var item = items.ElementAtOrDefault(itemIndex >= 0 ? itemIndex : itemOffset);
        var selectedMix = mixIndex ?? mixOffset;
        var recipe = this._mixes.ElementAtOrDefault(selectedMix);
        return new
        {
            groups,
            group = selectedGroup,
            q = hasQuery ? query : null,
            itemPage,
            itemPages = PageCount(items.Length, effectivePageSize),
            totalItems = items.Length,
            items = items.Skip(itemOffset).Take(effectivePageSize).Select(CatalogueItem).ToArray(),
            item = item is null ? null : this.Item(item),
            boxesEnabled = this._boxesEnabled,
            mixPage = currentMixPage,
            mixPages = PageCount(this._mixes.Length, effectivePageSize),
            mixes = this._mixes.Skip(mixOffset).Take(effectivePageSize).Select((row, offset) => new { index = mixOffset + offset, name = Name(row.Definition.Name), npc = Name(row.Npc.Designation) }).ToArray(),
            mix = recipe is null ? null : Mix(recipe, selectedMix),
        };
    }

    /// <summary>Reads a paged list of monsters that actually spawn in the active season, with maps and real drop rates.</summary>
    public object ReadMonsters(int page, int pageSize, int? number = null, string? q = null, IGameContext? gameContext = null)
    {
        var effectivePageSize = Math.Clamp(pageSize, 1, PageSize);
        var query = q?.Trim();
        var hasQuery = !string.IsNullOrEmpty(query);
        var grouped = this._spawned
            .Where(row => row.Monster.ObjectKind is NpcObjectKind.Monster or NpcObjectKind.Destructible)
            .GroupBy(row => row.Monster.Number)
            .Select(g =>
            {
                var first = g.First();
                var monster = first.Monster;
                return new
                {
                    monster,
                    first.Level,
                    hp = MonsterStat(monster, Stats.MaximumHealth),
                    maps = g.Select(r => new { number = r.Map.Number, name = Name(r.Map.Name), map = r.Map }).DistinctBy(m => m.number).ToArray(),
                };
            })
            .Where(entry => !hasQuery || MatchesName(entry.monster.Designation, query!))
            .Where(entry => !number.HasValue || entry.monster.Number == number.Value)
            .OrderBy(entry => entry.Level ?? int.MaxValue)
            .ThenBy(entry => entry.monster.Number)
            .ToArray();

        var clampedPage = ClampPage(page, grouped.Length, effectivePageSize);
        var offset = (clampedPage - 1) * effectivePageSize;
        var monsters = grouped.Skip(offset).Take(effectivePageSize).Select(entry =>
        {
            var monsterDrops = entry.monster.DropItemGroups.Where(HasConfiguredChance).Take(MaximumDetails)
                .Select(d => new
                {
                    name = Name(d.Description),
                    chance = Math.Round(d.Chance, 6),
                    source = "monster",
                    items = d.PossibleItems.Where(i => i.IsActive).Take(MaximumDetails).Select(i => Name(i.Name)).ToArray(),
                });
            var mapDrops = entry.Level is { } lvl && entry.monster.ObjectKind != NpcObjectKind.Destructible
                ? entry.maps.SelectMany(m =>
                {
                    var (mapItemMult, _) = gameContext is not null ? MapRulesPlugIn.GetDropModifiersOfMap(gameContext, m.number) : (1.0, 1.0);
                    return m.map.DropItemGroups
                        .Where(d => HasConfiguredChance(d) && DefaultDropGenerator.IsGroupRelevant(entry.monster, d) && lvl >= d.MinimumMonsterLevel && (d.MaximumMonsterLevel == 0 || lvl <= d.MaximumMonsterLevel))
                        .Select(d => new
                        {
                            name = Name(d.Description),
                            chance = Math.Round(d.Chance * mapItemMult, 6),
                            source = "map",
                            items = d.PossibleItems.Where(i => i.IsActive).Take(MaximumDetails).Select(i => Name(i.Name)).ToArray(),
                        });
                })
                : [];
            return new
            {
                entry.monster.Number,
                name = Name(entry.monster.Designation),
                entry.Level,
                entry.hp,
                maps = entry.maps.Take(MaximumDetails).Select(m => new { m.number, m.name }).ToArray(),
                drops = monsterDrops.Concat(mapDrops).Take(MaximumDetails).ToArray(),
            };
        }).ToArray();

        return new
        {
            page = clampedPage,
            pages = PageCount(grouped.Length, effectivePageSize),
            pageSize = effectivePageSize,
            total = grouped.Length,
            q = hasQuery ? query : null,
            monsters,
        };
    }

    /// <summary>Reads a paged list of active maps with EXP rate, drop rate, minimum level, and spawned monsters.</summary>
    public object ReadMaps(int page, int pageSize, int? number = null, string? q = null, IGameContext? gameContext = null)
    {
        var effectivePageSize = Math.Clamp(pageSize, 1, PageSize);
        var query = q?.Trim();
        var hasQuery = !string.IsNullOrEmpty(query);
        var filtered = this._maps
            .Where(map => !hasQuery || MatchesName(map.Name, query!))
            .Where(map => !number.HasValue || map.Number == number.Value)
            .ToArray();

        var clampedPage = ClampPage(page, filtered.Length, effectivePageSize);
        var offset = (clampedPage - 1) * effectivePageSize;
        var baseExp = gameContext?.ExperienceRate ?? 1.0f;
        var maps = filtered.Skip(offset).Take(effectivePageSize).Select(map =>
        {
            var (itemMult, zenMult) = gameContext is not null ? MapRulesPlugIn.GetDropModifiersOfMap(gameContext, map.Number) : (1.0, 1.0);
            var mapExpMult = map.ExpMultiplier > 0 ? map.ExpMultiplier : 1.0;
            var minLevel = map.EnterGates?.Select(g => (int)g.LevelRequirement).DefaultIfEmpty(0).Min() ?? 0;
            var monsters = this._spawned
                .Where(row => row.Map.Number == map.Number && row.Monster.ObjectKind is NpcObjectKind.Monster or NpcObjectKind.Destructible)
                .OrderBy(row => row.Level ?? int.MaxValue)
                .ThenBy(row => row.Monster.Number)
                .Take(MaximumSources)
                .Select(row => new
                {
                    row.Monster.Number,
                    name = Name(row.Monster.Designation),
                    row.Level,
                })
                .ToArray();
            return new
            {
                map.Number,
                name = Name(map.Name),
                expRate = Math.Round(baseExp * mapExpMult, 4),
                dropRate = Math.Round(itemMult, 4),
                zenDropRate = Math.Round(zenMult, 4),
                minimumLevel = minLevel,
                monsters,
            };
        }).ToArray();

        return new
        {
            page = clampedPage,
            pages = PageCount(filtered.Length, effectivePageSize),
            pageSize = effectivePageSize,
            total = filtered.Length,
            q = hasQuery ? query : null,
            maps,
        };
    }

    /// <summary>Limits public configured labels.</summary>
    /// <param name="value">The configured text.</param>
    /// <returns>The trimmed label, or null if there is no text.</returns>
    internal static string? Text(string? value)
    {
        var label = value?.Trim();
        return label is { Length: > 0 } ? label[..Math.Min(120, label.Length)] : null;
    }

    private static int PageCount(int total, int pageSize = PageSize) => Math.Max(1, (total + pageSize - 1) / pageSize);

    private static int ClampPage(int page, int total, int pageSize = PageSize) => Math.Clamp(page, 1, PageCount(total, pageSize));

    private static bool MatchesName(LocalizedString name, string query)
    {
        var en = Text(name.GetTranslation(English));
        var vi = Text(name.GetTranslation(Vietnamese));
        return (en is not null && en.Contains(query, StringComparison.OrdinalIgnoreCase))
            || (vi is not null && vi.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private static int? MonsterStat(MonsterDefinition monster, AttributeDefinition stat)
        => monster.Attributes?.FirstOrDefault(attribute => attribute.AttributeDefinition == stat)?.Value is { } value && float.IsFinite(value) ? (int)value : null;

    private static bool HasConfiguredChance(DropItemGroup group) => double.IsFinite(group.Chance) && group.Chance > 0;

    private static bool IsItemInPool(DropItemGroup group, ItemDefinition item)
        => HasConfiguredChance(group) && group.PossibleItems.Any(candidate => candidate.Group == item.Group && candidate.Number == item.Number);

    private static int? MonsterLevel(MonsterDefinition monster)
        => MonsterStat(monster, Stats.Level);

    private static object CatalogueItem(ItemDefinition item) => new { group = (int)item.Group, item.Number, name = Name(item.Name) };

    private object Item(ItemDefinition item)
    {
        var sources = this._spawned.Where(source => source.Monster.NumberOfMaximumItemDrops > 0
                && source.Monster.ObjectKind is NpcObjectKind.Monster or NpcObjectKind.Destructible)
            .Select(source => new
            {
                map = Name(source.Map.Name), monster = Name(source.Monster.Designation), source.Level,
                monsterPool = source.Monster.DropItemGroups.Any(group => IsItemInPool(group, item)),
                mapPool = source.Monster.ObjectKind != NpcObjectKind.Destructible && source.Level is { } level
                    && source.Map.DropItemGroups.Any(group => IsItemInPool(group, item) && DefaultDropGenerator.IsGroupRelevant(source.Monster, group) && DefaultDropGenerator.CanDropFromGroup(group, item, level)),
            }).Where(source => source.monsterPool || source.mapPool).Take(MaximumSources + 1).ToArray();
        var worldPools = this._configuration.DropItemGroups.Where(group => IsItemInPool(group, item)).Take(MaximumDetails)
            .Select(group => new { name = Name(group.Description), group.MinimumMonsterLevel, group.MaximumMonsterLevel }).ToArray();
        return new
        {
            item.Number,
            name = Name(item.Name),
            slot = item.ItemSlot is { } slot ? Name(slot.Description) : null,
            item.MaximumItemLevel,
            item.DropsFromMonsters,
            minimumMonsterLevel = item.DropLevel,
            item.MaximumDropLevel,
            classes = item.QualifiedCharacters.Where(character => character.IsActive).Take(MaximumDetails).Select(character => Name(character.Name)).ToArray(),
            requirements = item.Requirements.Where(requirement => Text(requirement.Attribute?.Designation) is not null).Take(MaximumDetails)
                .Select(requirement => new { attribute = Text(requirement.Attribute!.Designation), value = requirement.MinimumValue, requirement.MinimumItemLevel }).ToArray(),
            sources = sources.Take(MaximumSources).ToArray(),
            sourcesTruncated = sources.Length > MaximumSources,
            worldPools,
            contents = this._boxesEnabled ? Contents(item) : [],
            foundInBoxes = this._boxInputs[(item.Group, item.Number)].Take(MaximumDetails)
                .Select(source => new { name = Name(source.Box.Name), source.Level }).ToArray(),
        };
    }

    private static object[] Contents(ItemDefinition item) => item.DropItems.GroupBy(pool => pool.SourceItemLevel).OrderBy(group => group.Key)
        .Take(MaximumDetails).Select(group => (object)new
        {
            sourceLevel = group.Key,
            requiredCharacterLevel = group.Max(pool => pool.RequiredCharacterLevel),
            pools = group.Where(HasConfiguredChance).Take(MaximumDetails).Select(pool => new
            {
                kind = pool.ItemType.ToString(),
                money = pool.ItemType == SpecialItemType.Money ? (int?)pool.MoneyAmount : null,
                pool.MinimumLevel,
                pool.MaximumLevel,
                items = pool.PossibleItems.Where(definition => definition.IsActive).Take(MaximumDetails).Select(definition => Name(definition.Name)).ToArray(),
            }).ToArray(),
        }).ToArray();

    private static object Mix(Recipe recipe, int index)
    {
        var supported = WebsiteCraftingQuote.UsesSettings(recipe.Definition);
        var settings = supported ? recipe.Definition.SimpleCraftingSettings : null;
        return new
        {
            index,
            name = Name(recipe.Definition.Name),
            npc = Name(recipe.Npc.Designation),
            recipe.Maps,
            settings = settings is null ? null : new
            {
                basePercent = settings.NpcPriceDivisor > 0 ? null : (int?)settings.SuccessPercent,
                maximumPercent = settings.MaximumSuccessPercent > 0 ? Math.Min((int)settings.MaximumSuccessPercent, FullPercentage) : FullPercentage,
                npcPriceDivisor = settings.NpcPriceDivisor > 0 ? (int?)settings.NpcPriceDivisor : null,
                fixedZen = settings.Money,
                zenPerFinalPercentage = settings.MoneyPerFinalSuccessPercentage,
                ingredients = settings.RequiredItems.Take(MaximumDetails).Select(material => new
                {
                    items = material.PossibleItems.Where(item => item.IsActive).Take(MaximumDetails).Select(item => Name(item.Name)).ToArray(),
                    acceptsAnyItem = material.PossibleItems.Count == 0,
                    material.MinimumAmount,
                    material.MaximumAmount,
                    material.MinimumItemLevel,
                    material.MaximumItemLevel,
                    material.NpcPriceDivisor,
                    material.AddPercentage,
                    material.Reference,
                    options = material.RequiredItemOptions.Take(MaximumDetails).Select(option => Name(option.Name)).ToArray(),
                }).ToArray(),
                results = settings.ResultItems.Where(result => result.ItemDefinition is { IsActive: true } || result.Reference > 0)
                    .Take(MaximumDetails).Select(result => new
                    {
                        name = result.ItemDefinition is { IsActive: true } item ? Name(item.Name) : null,
                        result.RandomMinimumLevel,
                        result.RandomMaximumLevel,
                        result.Reference,
                        result.AddLevel,
                    }).ToArray(),
            },
        };
    }

    private static PublicName Name(LocalizedString name) => new(Text(name.GetTranslation(English)), Text(name.GetTranslation(Vietnamese)));

    private sealed record PublicName(string? En, string? Vi);

    private sealed record BoxInput((byte Group, short Number) Target, ItemDefinition Box, byte Level);

    private sealed record Recipe(MonsterDefinition Npc, PublicName[] Maps, ItemCrafting Definition);
}
