// <copyright file="GoldenMonstersAppearUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Lets the golden monsters 493 to 502 appear in the Golden Invasion, each on its own map, with a Box of Kundun, and
/// gives a box to the golden monsters 54, 81 and 83, which had none.
/// </summary>
/// <remarks>
/// It runs on new databases, too, after <see cref="BossDropsUpdatePlugIn"/>, which adds the monsters.
/// What the host set up stays: a monster with drops, a monster which is in the list of the invasion already, an empty
/// list and all other settings of the invasion.
/// Of these monsters only 54 is part of Classic, see <see cref="GoldenSoldierBoxUpdatePlugInClassic"/>.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoldenMonstersAppearUpdatePlugIn_Name), Description = nameof(PlugInResources.GoldenMonstersAppearUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3C58E0A7-91D4-4B6E-A2F9-07D6B15C84E2")]
public class GoldenMonstersAppearUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The number of the Golden Soldier.</summary>
    internal const ushort GoldenSoldier = 54;

    /// <summary>The level of the box of the Golden Soldier.</summary>
    internal const byte GoldenSoldierBox = 2;

    private const ushort Dungeon = 1;
    private const ushort LostTower = 4;
    private const ushort Icarus = 10;
    private const ushort Aida = 33;
    private const ushort KanturuRuins = 37;
    private const ushort KanturuRelics = 38;
    private const ushort Elbeland = 51;
    private const ushort SwampOfCalmness = 56;
    private const ushort Raklion = 57;

    /// <summary>
    /// The monsters with their count and maps. The box is the one of the golden monster with the nearest level: 53 (level 53)
    /// has +2, 79 (80) has +3, 80 (83) has +4 and 82 (90) has +5.
    /// </summary>
    private static readonly (ushort Monster, ushort Count, ushort[] Maps, byte Box)[] Monsters =
    [
        (493, 5, [Dungeon], 2),
        (494, 5, [LostTower], 3),
        (495, 5, [Aida], 4),
        (496, 5, [Icarus], 5),
        (497, 3, [KanturuRuins], 5),
        (498, 3, [KanturuRelics], 5),
        (499, 3, [Raklion], 5),
        (500, 3, [SwampOfCalmness], 5),
        (501, 3, [KanturuRuins, Raklion], 5),
        (502, 5, [Elbeland], 2),
    ];

    /// <summary>
    /// The three golden monsters without a drop, with the box of the other golden monster of their map (owner, 25 Dec 2026):
    /// 54 as 53 in Devias, 81 as 80 in Atlans, 83 as 82 in Tarkan. The Golden Dragon (79) visits Devias, too, but has no map
    /// of its own, and 53 is nearer to the level of 54.
    /// </summary>
    private static readonly (ushort Monster, byte Box)[] MonstersWithoutBox = [(GoldenSoldier, GoldenSoldierBox), (81, 4), (83, 5)];

    /// <inheritdoc />
    public override string Name => PlugInResources.GoldenMonstersAppearUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.GoldenMonstersAppearUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 3, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(BossDropsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (number, box) in Monsters.Select(m => (m.Monster, m.Box)).Concat(MonstersWithoutBox))
        {
            AddBox(context, gameConfiguration, number, box);
        }

        foreach (var plugIn in gameConfiguration.PlugInConfigurations.Where(c => c.TypeId == typeof(GoldenInvasionPlugIn).GUID))
        {
            AddToInvasion(plugIn);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Adds a sure Box of Kundun to a monster which has no drops of its own.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="number">The number of the monster.</param>
    /// <param name="boxLevel">The level of the box, from 1 to 5.</param>
    internal static void AddBox(IContext context, GameConfiguration gameConfiguration, ushort number, byte boxLevel)
    {
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == number) is not { DropItemGroups.Count: 0 } monster
            || gameConfiguration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 11) is not { } box)
        {
            return;
        }

        var group = context.CreateNew<DropItemGroup>();
        group.Chance = 1;
        group.ItemLevel = (byte)(7 + boxLevel);
        group.Description = DropGroupDescriptions.ResourceManager.GetLocalizedString($"BoxOfKundunPlus{boxLevel}");
        group.Monster = monster;
        group.PossibleItems.Add(box);
        monster.DropItemGroups.Add(group);
        gameConfiguration.DropItemGroups.Add(group);
    }

    /// <summary>Adds the missing monsters to the end of the saved list; nothing else of the settings changes.</summary>
    /// <param name="plugIn">The saved settings of the Golden Invasion.</param>
    private static void AddToInvasion(PlugInConfiguration plugIn)
    {
        if (string.IsNullOrWhiteSpace(plugIn.CustomConfiguration))
        {
            plugIn.SetConfiguration(InvasionConfigurationDefaults.Golden, null);
        }

        JsonNode? settings;
        try
        {
            settings = JsonNode.Parse(plugIn.CustomConfiguration!);
        }
        catch (JsonException)
        {
            // Settings this update can't read stay as they are; the monsters can be added on the admin panel.
            return;
        }

        // A list which the admin panel saved is in "$values".
        var saved = (settings as JsonObject)?[nameof(PeriodicInvasionConfiguration.Mobs)];
        if ((saved as JsonArray ?? (saved as JsonObject)?["$values"] as JsonArray) is not { Count: > 0 } mobs)
        {
            return;
        }

        var present = mobs.Select(mob => (int?)(mob as JsonObject)?[nameof(InvasionSpawnConfiguration.MonsterId)]).ToHashSet();
        foreach (var (number, count, maps, _) in Monsters.Where(m => !present.Contains(m.Monster)))
        {
            mobs.Add(JsonSerializer.SerializeToNode(new InvasionSpawnConfiguration(number, count, maps, SpawnMapStrategy.RandomMap)));
        }

        plugIn.CustomConfiguration = settings!.ToJsonString();
    }
}
