// <copyright file="AddIllusionTempleArenaMonstersUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.VersionSeasonSix.Maps;
using HNMO.PlugIns;

/// <summary>
/// Adds the missing arena monsters of the illusion temples: the third variant of temple 5 (400), and the
/// three variants of temple 6 (401 to 403) with their spawns. Without them, the players of temple 6 had no
/// way to earn the points for the special skills of the event.
/// </summary>
/// <remarks>
/// A spawn of temple 5 only gets its new monster when it still has the previous default one, so a spawn
/// which the server owner changed stays as it is. Temple 6 only gets the spawns which don't exist yet.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AddIllusionTempleArenaMonstersUpdatePlugIn_Name), Description = nameof(PlugInResources.AddIllusionTempleArenaMonstersUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5E0B7C9A-6A2D-4B7E-9C43-8D1F3E5A7B24")]
public class AddIllusionTempleArenaMonstersUpdatePlugIn : UpdatePlugInBase
{
    private const short FirstSpawnNumber = 120;

    private const short Temple5FirstMonster = 398;

    private const short Temple6FirstMonster = 401;

    /// <summary>
    /// The stats of the added monster variants. They're equal to the ones of a new installation.
    /// </summary>
    private static readonly (short Number, int Level, int Hp, int MinDmg, int MaxDmg, int Defense, int AttackRate, int DefenseRate, byte AttackRange, short ViewRange, int MoveDelayMs, int AttackDelayMs)[] ArenaMonsterStats =
    [
        (400, 87, 26100, 635, 655, 490, 900, 335, 1, 6, 1600, 2000),
        (401, 112, 36000, 720, 740, 550, 1015, 405, 4, 4, 800, 1600),
        (402, 112, 36000, 740, 760, 570, 1080, 440, 4, 4, 800, 1600),
        (403, 114, 36800, 760, 780, 590, 1190, 485, 1, 6, 1600, 2000),
    ];

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(IllusionTempleDataUpdatePlugIn).GUID];

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => PlugInResources.AddIllusionTempleArenaMonstersUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.AddIllusionTempleArenaMonstersUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        AddMonsterDefinitions(context, gameConfiguration);

        if (gameConfiguration.Maps.FirstOrDefault(map => map.Number == IllusionTemple5.Number) is { } temple5)
        {
            UpdateTemple5Spawns(gameConfiguration, temple5);
        }

        if (gameConfiguration.Maps.FirstOrDefault(map => map.Number == IllusionTemple6.Number) is { } temple6)
        {
            AddTemple6Spawns(context, gameConfiguration, temple6);
        }

        return ValueTask.CompletedTask;
    }

    private static void AddMonsterDefinitions(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var spirit in ArenaMonsterStats)
        {
            if (gameConfiguration.Monsters.Any(monster => monster.Number == spirit.Number))
            {
                continue;
            }

            var def = context.CreateNew<MonsterDefinition>();
            def.Number = spirit.Number;
            def.Designation = LocalizedString.FromResource(() => MonsterNames.IllusionSorcererSpirit);
            def.MoveRange = 3;
            def.AttackRange = spirit.AttackRange;
            def.ViewRange = spirit.ViewRange;
            def.MoveDelay = TimeSpan.FromMilliseconds(spirit.MoveDelayMs);
            def.AttackDelay = TimeSpan.FromMilliseconds(spirit.AttackDelayMs);
            def.RespawnDelay = TimeSpan.FromSeconds(10);
            def.Attribute = 2;
            def.NumberOfMaximumItemDrops = 1;
            var attributes = new Dictionary<AttributeDefinition, float>
            {
                { Stats.Level, spirit.Level },
                { Stats.MaximumHealth, spirit.Hp },
                { Stats.MinimumPhysBaseDmg, spirit.MinDmg },
                { Stats.MaximumPhysBaseDmg, spirit.MaxDmg },
                { Stats.DefenseBase, spirit.Defense },
                { Stats.AttackRatePvm, spirit.AttackRate },
                { Stats.DefenseRatePvm, spirit.DefenseRate },
            };
            def.AddAttributes(attributes, context, gameConfiguration);
            gameConfiguration.Monsters.Add(def);
            def.SetGuid(def.Number);
        }
    }

    private static void UpdateTemple5Spawns(GameConfiguration gameConfiguration, GameMapDefinition map)
    {
        for (var i = 0; i < IllusionTemple5.SorcererSpiritPositions.Length; i++)
        {
            // The spawns used to alternate between 398 and 399.
            var previousMonster = Temple5FirstMonster + (i % 2);
            if (FindSpawn(map, i) is { } spawn
                && spawn.MonsterDefinition?.Number == previousMonster
                && FindMonster(gameConfiguration, Temple5FirstMonster + (i % 3)) is { } monster)
            {
                spawn.MonsterDefinition = monster;
            }
        }
    }

    private static void AddTemple6Spawns(IContext context, GameConfiguration gameConfiguration, GameMapDefinition map)
    {
        for (var i = 0; i < IllusionTemple5.SorcererSpiritPositions.Length; i++)
        {
            if (FindSpawn(map, i) is not null
                || FindMonster(gameConfiguration, Temple6FirstMonster + (i % 3)) is not { } monster)
            {
                continue;
            }

            var (x, y) = IllusionTemple5.SorcererSpiritPositions[i];
            var spawn = context.CreateNew<MonsterSpawnArea>();
            spawn.SetGuid(map.Number, (short)(FirstSpawnNumber + i));
            spawn.GameMap = map;
            spawn.MonsterDefinition = monster;
            spawn.Quantity = 1;
            spawn.Direction = Direction.Undefined;
            spawn.SpawnTrigger = SpawnTrigger.AutomaticDuringEvent;
            spawn.X1 = x;
            spawn.X2 = x;
            spawn.Y1 = y;
            spawn.Y2 = y;
            map.MonsterSpawns.Add(spawn);
        }
    }

    private static MonsterDefinition? FindMonster(GameConfiguration gameConfiguration, int number)
        => gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == number);

    private static MonsterSpawnArea? FindSpawn(GameMapDefinition map, int index)
    {
        var id = GuidHelper.CreateGuid<MonsterSpawnArea>(map.Number, (short)(FirstSpawnNumber + index));
        return map.MonsterSpawns.FirstOrDefault(spawn => spawn.GetId() == id);
    }
}
