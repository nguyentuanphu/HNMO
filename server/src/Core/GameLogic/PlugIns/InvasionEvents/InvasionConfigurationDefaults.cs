// <copyright file="InvasionConfigurationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The usual settings of the invasions.</summary>
public static class InvasionConfigurationDefaults
{
    private const ushort Lorencia = 0;
    private const ushort Devias = 2;
    private const ushort Noria = 3;
    private const ushort LostTower = 4;
    private const ushort Atlans = 7;
    private const ushort Tarkan = 8;
    private const ushort Icarus = 10;
    private const ushort Aida = 33;
    private const ushort Kanturu = 37;
    private const ushort KanturuRemain = 38;
    private const ushort Elbeland = 51;
    private const ushort SwampOfCalmness = 56;
    private const ushort Raklion = 57;
    private const ushort Acheron = 91;
    private const ushort Debenter = 95;
    private const ushort UrukMountain = 100;

    /// <summary>Gets the invasion of the golden monsters (including Season 6+ golden monsters 493..502).</summary>
    public static PeriodicInvasionConfiguration Golden => Create(
        new(0, 30),
        Mob(43, 20, Lorencia),
        Mob(78, 20, Noria),
        Mob(54, 20, Devias),
        Mob(53, 10, Devias),
        Mob(81, 20, Atlans),
        Mob(80, 10, Atlans),
        Mob(83, 20, Tarkan),
        Mob(82, 10, Tarkan),
        Mob(79, 10, Lorencia, Noria, Devias),
        Mob(493, 10, Devias),
        Mob(494, 10, LostTower),
        Mob(495, 10, Aida),
        Mob(496, 10, Icarus),
        Mob(497, 10, Kanturu),
        Mob(498, 10, KanturuRemain),
        Mob(499, 10, Raklion),
        Mob(500, 10, SwampOfCalmness),
        Mob(501, 5, Tarkan, Atlans),
        Mob(502, 10, Elbeland));

    /// <summary>Gets the invasion of the red dragons.</summary>
    public static PeriodicInvasionConfiguration RedDragon => Create(new(1, 30), Mob(44, 5, Lorencia, Noria, Devias));

    /// <summary>Gets the invasion of the white wizard with his army.</summary>
    /// <remarks>Unconfirmed: the army has the same maps, which only matters if somebody switches the common map off.</remarks>
    public static PeriodicInvasionConfiguration WhiteWizard
    {
        get
        {
            var result = Create(
                new(2, 30),
                Mob(135, 1, Lorencia, Noria, Devias),
                Mob(136, 15, Lorencia, Noria, Devias),
                Mob(137, 10, Lorencia, Noria, Devias));
            result.ForceSingleMap = true;
            result.Mobs[0].AnnounceDeath = true;
            return result;
        }
    }

    /// <summary>Gets the invasion of lunar rabbits.</summary>
    public static PeriodicInvasionConfiguration Rabbit
    {
        get
        {
            var result = Create(
                new(0, 15),
                Mob(418, 20, Lorencia, Noria, Devias),
                Mob(420, 10, Lorencia, Noria, Devias));
            result.TaskDuration = TimeSpan.FromMinutes(20);
            result.ForceSingleMap = true;
            result.Mobs[1].AnnounceDeath = true;
            return result;
        }
    }

    /// <summary>Gets the invasion of snowmen and cursed santa.</summary>
    public static PeriodicInvasionConfiguration Snowman
    {
        get
        {
            var result = Create(
                new(1, 15),
                Mob(477, 15, Devias, Lorencia, Noria),
                Mob(466, 10, Devias, Lorencia, Noria),
                Mob(476, 5, Devias, Lorencia, Noria));
            result.TaskDuration = TimeSpan.FromMinutes(20);
            result.ForceSingleMap = true;
            result.Mobs[2].AnnounceDeath = true;
            return result;
        }
    }

    /// <summary>Gets the Season 9 invasion monster groups (Acheron / Debenter / Uruk Mountain).</summary>
    public static IReadOnlyList<InvasionSpawnConfiguration> SeasonNineInvasions { get; } =
    [
        Mob(586, 5, Acheron),
        Mob(587, 5, Acheron),
        Mob(608, 5, Debenter),
        Mob(609, 5, Debenter),
        Mob(669, 3, UrukMountain),
        Mob(670, 3, UrukMountain),
    ];

    /// <summary>Gets the default Uruk Mountain guard spawns (Season 9 map 100).</summary>
    public static IReadOnlyList<InvasionSpawnConfiguration> UrukGuards { get; } =
    [
        Mob(657, 4, UrukMountain),
        Mob(658, 4, UrukMountain),
    ];

    /// <summary>Gets the maps which can show that dragons fly over them.</summary>
    internal static IReadOnlyList<ushort> DragonMapIds { get; } = [Lorencia, Noria, Devias];

    /// <summary>Returns Uruk guard spawn defaults only on Season 9 realms.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns>Guard spawn configurations for Season 9; empty otherwise.</returns>
    public static IReadOnlyList<InvasionSpawnConfiguration> GetUrukGuards(RealmKind realm)
        => realm == RealmKind.SeasonNine ? UrukGuards : [];

    /// <summary>Returns Season 9 invasion spawn defaults only on Season 9 realms.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns>Invasion spawn configurations for Season 9; empty otherwise.</returns>
    public static IReadOnlyList<InvasionSpawnConfiguration> GetSeasonNineInvasions(RealmKind realm)
        => realm == RealmKind.SeasonNine ? SeasonNineInvasions : [];

    private static PeriodicInvasionConfiguration Create(TimeOnly first, params InvasionSpawnConfiguration[] mobs) => new()
    {
        Timetable = PeriodicTaskConfiguration.Every(TimeSpan.FromHours(4), first),
        PreStartMessageDelay = TimeSpan.FromSeconds(3),
        TaskDuration = TimeSpan.FromMinutes(30),
        StartMessage = LocalizedString.FromResource(() => PlugInResources.BaseInvasionPlugIn_DefaultStartMessage),
        Mobs = [.. mobs],
    };

    private static InvasionSpawnConfiguration Mob(ushort number, ushort count, params ushort[] maps) => new() { MonsterId = number, Count = count, MapIds = [.. maps] };
}
