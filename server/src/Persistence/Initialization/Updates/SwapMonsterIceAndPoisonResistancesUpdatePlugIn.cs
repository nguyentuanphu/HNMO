// <copyright file="SwapMonsterIceAndPoisonResistancesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Un-swaps the ice and poison resistances of the monsters whose columns were swapped when applying
/// <see cref="MonsterResistancesFromSuitesUpdatePlugIn"/> on existing databases.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("A47E9C1B-6D23-4B8F-9A51-3E8C7D4F20B9")]
public class SwapMonsterIceAndPoisonResistancesUpdatePlugIn : MonsterValuesUpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Restore swapped monster ice and poison resistances";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Restores the ice and poison resistances of monsters whose ice and poison values were swapped by the earlier suites update.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 7, 45, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => false;

    /// <inheritdoc />
    public override IReadOnlyList<MonsterValueChange> Changes => ChangeList;

    /// <summary>
    /// Gets the changes: monster number, resistance, earlier swapped value, corrected value.
    /// </summary>
    internal static IReadOnlyList<MonsterValueChange> ChangeList { get; } =
    [
        new(8, MonsterValue.IceResistance, 6, 2), // Poison Bull
        new(8, MonsterValue.PoisonResistance, 2, 6),
        new(12, MonsterValue.IceResistance, 2, 0), // Larva
        new(12, MonsterValue.PoisonResistance, 0, 2),
        new(13, MonsterValue.IceResistance, 3, 1), // Hell Spider
        new(13, MonsterValue.PoisonResistance, 1, 3),
        new(17, MonsterValue.IceResistance, 2, 0), // Cyclops
        new(17, MonsterValue.PoisonResistance, 0, 2),
        new(19, MonsterValue.IceResistance, 0, 3), // Yeti
        new(19, MonsterValue.PoisonResistance, 3, 0),
        new(20, MonsterValue.IceResistance, 1, 4), // Elite Yeti
        new(20, MonsterValue.PoisonResistance, 4, 1),
        new(22, MonsterValue.IceResistance, 0, 3), // Ice Monster
        new(22, MonsterValue.PoisonResistance, 3, 0),
        new(23, MonsterValue.IceResistance, 0, 3), // Hommerd
        new(23, MonsterValue.PoisonResistance, 3, 0),
        new(24, MonsterValue.IceResistance, 0, 2), // Worm
        new(24, MonsterValue.PoisonResistance, 2, 0),
        new(25, MonsterValue.IceResistance, 4, 5), // Ice Queen
        new(25, MonsterValue.PoisonResistance, 5, 4),
        new(39, MonsterValue.IceResistance, 6, 4), // Poison Shadow
        new(39, MonsterValue.PoisonResistance, 4, 6),
        new(44, MonsterValue.IceResistance, 9, 7), // Red Dragon
        new(44, MonsterValue.PoisonResistance, 7, 9),
        new(47, MonsterValue.IceResistance, 6, 2), // Valkyrie
        new(47, MonsterValue.PoisonResistance, 2, 6),
        new(70, MonsterValue.IceResistance, 9, 11), // Queen Rainer
        new(70, MonsterValue.PoisonResistance, 11, 9),
        new(79, MonsterValue.IceResistance, 9, 7), // Golden Dragon
        new(79, MonsterValue.PoisonResistance, 7, 9),
        new(80, MonsterValue.IceResistance, 9, 7), // Golden Lizard King
        new(80, MonsterValue.PoisonResistance, 7, 9),
        new(82, MonsterValue.IceResistance, 9, 7), // Golden Tantallos
        new(82, MonsterValue.PoisonResistance, 7, 9),
        new(83, MonsterValue.IceResistance, 9, 7), // Golden Wheel
        new(83, MonsterValue.PoisonResistance, 7, 9),
    ];
}
