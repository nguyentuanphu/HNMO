// <copyright file="BaseContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

/// <summary>The few objects which each new database has, whatever its content comes from. What is there already stays as it is.</summary>
public static class BaseContent
{
    /// <summary>The number of the Arena Herald.</summary>
    public const short ArenaHeraldNumber = 900;

    private const short FirstPlaceOfTheHerald = 4000;

    private static readonly (short Number, SpecialItemType Type, double Chance, string Description)[] DropGroups =
    [
        (1, SpecialItemType.Money, 0.5, "Money||vi=Zen"),
        (2, SpecialItemType.RandomItem, 0.3, "Random items||vi=Vật phẩm ngẫu nhiên"),
        (3, SpecialItemType.Excellent, 0.002, "Excellent items||vi=Vật phẩm Excellent"),
        (4, SpecialItemType.Jewel, 0.001, "Jewels||vi=Ngọc"),
    ];

    private static readonly (short Map, byte X, byte Y)[] PlacesOfTheHerald = [(0, 133, 117), (2, 199, 34), (3, 170, 108), (51, 48, 222)];

    /// <summary>Adds the groups of drops which count everywhere, each to all maps. The one for excellent items needs excellent options.</summary>
    /// <param name="context">The context.</param>
    /// <param name="configuration">The configuration with its maps.</param>
    public static void AddDropGroups(IContext context, GameConfiguration configuration)
    {
        var hasExcellentOptions = configuration.ItemOptions.Any(x => x.PossibleOptions.Any(option => option.OptionType?.Id == ItemOptionTypes.Excellent.Id));
        foreach (var (number, type, chance, description) in DropGroups)
        {
            var id = SeedIds.Create<DropItemGroup>(number);
            if (configuration.DropItemGroups.Any(x => x.GetId() == id) || (type == SpecialItemType.Excellent && !hasExcellentOptions))
            {
                continue;
            }

            var group = (DropItemGroup)context.CreateNewWithId(typeof(DropItemGroup), id);
            (group.ItemType, group.Chance, group.Description) = (type, chance, description);
            group.ItemLevel = type == SpecialItemType.Excellent ? 0 : null;
            configuration.DropItemGroups.Add(group);
            foreach (var map in configuration.Maps)
            {
                map.DropItemGroups.Add(group);
            }
        }
    }

    /// <summary>Adds the Arena Herald, who stands in each of the four towns which is there.</summary>
    /// <param name="context">The context.</param>
    /// <param name="configuration">The configuration with its maps.</param>
    public static void AddArenaHerald(IContext context, GameConfiguration configuration)
    {
        if (configuration.Monsters.FirstOrDefault(x => x.Number == ArenaHeraldNumber) is not { } herald)
        {
            herald = (MonsterDefinition)context.CreateNewWithId(typeof(MonsterDefinition), SeedIds.Create<MonsterDefinition>(ArenaHeraldNumber));
            (herald.Number, herald.Designation, herald.ObjectKind) = (ArenaHeraldNumber, "Arena Herald||vi=Sứ giả Đấu trường", NpcObjectKind.PassiveNpc);
            configuration.Monsters.Add(herald);
        }

        foreach (var (number, x, y) in PlacesOfTheHerald)
        {
            if (configuration.Maps.FirstOrDefault(map => map.Number == number && map.Discriminator == 0) is { } town
                && town.MonsterSpawns.All(spawn => spawn.MonsterDefinition?.Number != ArenaHeraldNumber))
            {
                var place = (MonsterSpawnArea)context.CreateNewWithId(typeof(MonsterSpawnArea), SeedIds.Create<MonsterSpawnArea>((short)(FirstPlaceOfTheHerald + number), ArenaHeraldNumber));
                (place.MonsterDefinition, place.GameMap, place.Quantity, place.Direction) = (herald, town, 1, Direction.South);
                (place.X1, place.X2, place.Y1, place.Y2) = (x, x, y, y);
                town.MonsterSpawns.Add(place);
            }
        }
    }
}
