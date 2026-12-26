// <copyright file="InvasionConfigurationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;

/// <summary>
/// Provides ready-to-use default configurations for the built-in invasion types.
/// </summary>
public static class InvasionConfigurationDefaults
{
    /// <summary>
    /// Gets the golden monsters 493 to 502, each on its own map. Classic doesn't have them.
    /// </summary>
    public static IList<InvasionSpawnConfiguration> GoldenMonstersOfOtherMaps =>
    [
        new(493, 5, [InvasionMaps.Dungeon], SpawnMapStrategy.RandomMap),
        new(494, 5, [InvasionMaps.LostTower], SpawnMapStrategy.RandomMap),
        new(495, 5, [InvasionMaps.Aida], SpawnMapStrategy.RandomMap),
        new(496, 5, [InvasionMaps.Icarus], SpawnMapStrategy.RandomMap),
        new(497, 3, [InvasionMaps.KanturuRuins], SpawnMapStrategy.RandomMap),
        new(498, 3, [InvasionMaps.KanturuRelics], SpawnMapStrategy.RandomMap),
        new(499, 3, [InvasionMaps.Raklion], SpawnMapStrategy.RandomMap),
        new(500, 3, [InvasionMaps.SwampOfCalmness], SpawnMapStrategy.RandomMap),
        new(501, 3, [InvasionMaps.KanturuRuins, InvasionMaps.Raklion], SpawnMapStrategy.RandomMap),
        new(502, 5, [InvasionMaps.Elbeland], SpawnMapStrategy.RandomMap),
    ];

    /// <summary>
    /// Gets the default configuration for the Golden Invasion event.
    /// </summary>
    public static PeriodicInvasionConfiguration Golden => new()
    {
        TaskDuration = TimeSpan.FromMinutes(30),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        StartMessage = LocalizedString.WithVietnamese("[{mapName}] Golden invasion!", "[{mapName}] Rồng Vàng / Quái Vàng xâm lăng!"),
        EndMessage = LocalizedString.WithVietnamese("[{mapName}] Golden invasion has ended.", "[{mapName}] Đợt Rồng Vàng / Quái Vàng xâm lăng đã kết thúc."),
        Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromHours(4), new TimeOnly(0, 30)).ToList(),
        Mobs =
        [
            new(InvasionMonsters.GoldenBudgeDragon, 20, [InvasionMaps.Lorencia], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenGoblin, 20, [InvasionMaps.Noria], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenSoldier, 20, [InvasionMaps.Devias], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenTitan, 10, [InvasionMaps.Devias], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenVepar, 20, [InvasionMaps.Atlans], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenLizardKing, 10, [InvasionMaps.Atlans], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenWheel, 20, [InvasionMaps.Tarkan], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenTantallos, 10, [InvasionMaps.Tarkan], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.GoldenDragon, 10, [InvasionMaps.Lorencia, InvasionMaps.Noria, InvasionMaps.Devias], SpawnMapStrategy.RandomMap),
            .. ClassicRules.Active ? [] : GoldenMonstersOfOtherMaps,
        ],
    };

    /// <summary>
    /// Gets the default configuration for the Red Dragon Invasion event.
    /// </summary>
    public static PeriodicInvasionConfiguration RedDragon => new()
    {
        TaskDuration = TimeSpan.FromMinutes(30),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        StartMessage = LocalizedString.WithVietnamese("[{mapName}] Red Dragon invasion!", "[{mapName}] Rồng Đỏ xâm lăng!"),
        EndMessage = LocalizedString.WithVietnamese("[{mapName}] Red Dragon invasion has ended.", "[{mapName}] Đợt Rồng Đỏ xâm lăng đã kết thúc."),
        Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromHours(4), new TimeOnly(1, 30)).ToList(),
        Mobs =
        [
            new(InvasionMonsters.RedDragon, 5, [InvasionMaps.Lorencia, InvasionMaps.Noria, InvasionMaps.Devias], SpawnMapStrategy.RandomMap),
        ],
    };

    /// <summary>
    /// Gets the default configuration for the White Wizard Invasion event.
    /// </summary>
    public static PeriodicInvasionConfiguration WhiteWizard => new()
    {
        TaskDuration = TimeSpan.FromMinutes(30),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        StartMessage = LocalizedString.WithVietnamese("[{mapName}] White Wizard corps invasion!", "[{mapName}] Quân đoàn Phù Thủy Trắng xâm lăng!"),
        EndMessage = LocalizedString.WithVietnamese("[{mapName}] White Wizard corps invasion has ended.", "[{mapName}] Đợt Quân đoàn Phù Thủy Trắng xâm lăng đã kết thúc."),
        ForceSingleMap = true,
        Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromHours(4), new TimeOnly(2, 30)).ToList(),
        Mobs =
        [
            new(InvasionMonsters.WhiteWizard, 1, [InvasionMaps.Lorencia, InvasionMaps.Noria, InvasionMaps.Devias], SpawnMapStrategy.RandomMap, announceDeath: true),
            new(InvasionMonsters.DestructiveOgreSoldier, 15, [], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.DestructiveOgreArcher, 10, [], SpawnMapStrategy.RandomMap),
        ],
    };

    /// <summary>
    /// Gets the default configuration for the Lunar Rabbit Invasion event.
    /// </summary>
    public static PeriodicInvasionConfiguration Rabbits => new()
    {
        TaskDuration = TimeSpan.FromMinutes(20),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        StartMessage = LocalizedString.WithVietnamese("[{mapName}] Lunar Rabbit invasion!", "[{mapName}] Thỏ Ngọc xâm lăng!"),
        EndMessage = LocalizedString.WithVietnamese("[{mapName}] Lunar Rabbit invasion has ended.", "[{mapName}] Đợt Thỏ Ngọc xâm lăng đã kết thúc."),
        ForceSingleMap = true,
        Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromHours(4), new TimeOnly(0, 15)).ToList(),
        Mobs =
        [
            new(InvasionMonsters.StrangeRabbit, 20, [InvasionMaps.Lorencia, InvasionMaps.Noria, InvasionMaps.Devias], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.HideousRabbit, 10, [], SpawnMapStrategy.RandomMap, announceDeath: true),
        ],
    };

    /// <summary>
    /// Gets the default configuration for the Snowman Invasion event.
    /// </summary>
    public static PeriodicInvasionConfiguration Snowmen => new()
    {
        TaskDuration = TimeSpan.FromMinutes(20),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        StartMessage = LocalizedString.WithVietnamese("[{mapName}] Snowman invasion!", "[{mapName}] Người Tuyết xâm lăng!"),
        EndMessage = LocalizedString.WithVietnamese("[{mapName}] Snowman invasion has ended.", "[{mapName}] Đợt Người Tuyết xâm lăng đã kết thúc."),
        ForceSingleMap = true,
        Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromHours(4), new TimeOnly(1, 15)).ToList(),
        Mobs =
        [
            new(InvasionMonsters.TransformedSnowman, 15, [InvasionMaps.Devias, InvasionMaps.Lorencia, InvasionMaps.Noria], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.CursedGoblin, 10, [], SpawnMapStrategy.RandomMap),
            new(InvasionMonsters.CursedSanta, 5, [], SpawnMapStrategy.RandomMap, announceDeath: true),
        ],
    };
}