// <copyright file="BaseContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;

/// <summary>The few objects which each new database has, whatever its content comes from. What is there already stays as it is.</summary>
/// <remarks>Unconfirmed: the texts, that each map has all four groups of drops, and the identifiers of the Arena Herald's places beside the first one.</remarks>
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

    /// <summary>Adds the four groups of drops which count everywhere, each to all maps.</summary>
    /// <param name="context">The context.</param>
    /// <param name="configuration">The configuration with its maps.</param>
    public static void AddDropGroups(IContext context, GameConfiguration configuration)
    {
        foreach (var (number, type, chance, description) in DropGroups)
        {
            var id = SeedIds.Create<DropItemGroup>(number);
            if (configuration.DropItemGroups.Any(x => x.GetId() == id))
            {
                continue;
            }

            var group = (DropItemGroup)context.CreateNewWithId(typeof(DropItemGroup), id);
            (group.ItemType, group.Chance, group.Description) = (type, chance, description);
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
        if (configuration.Monsters.Any(x => x.Number == ArenaHeraldNumber))
        {
            return;
        }

        var herald = (MonsterDefinition)context.CreateNewWithId(typeof(MonsterDefinition), SeedIds.Create<MonsterDefinition>(ArenaHeraldNumber));
        (herald.Number, herald.Designation, herald.ObjectKind) = (ArenaHeraldNumber, "Arena Herald||vi=Sứ Giả Đấu Trường", NpcObjectKind.PassiveNpc);
        configuration.Monsters.Add(herald);
        for (var i = 0; i < PlacesOfTheHerald.Length; i++)
        {
            var (number, x, y) = PlacesOfTheHerald[i];
            if (configuration.Maps.FirstOrDefault(map => map.Number == number && map.Discriminator == 0) is { } town)
            {
                var place = (MonsterSpawnArea)context.CreateNewWithId(typeof(MonsterSpawnArea), SeedIds.Create<MonsterSpawnArea>((short)(FirstPlaceOfTheHerald + i), ArenaHeraldNumber));
                (place.MonsterDefinition, place.GameMap, place.Quantity) = (herald, town, 1);
                (place.X1, place.X2, place.Y1, place.Y2) = (x, x, y, y);
                town.MonsterSpawns.Add(place);
            }
        }
    }
}
