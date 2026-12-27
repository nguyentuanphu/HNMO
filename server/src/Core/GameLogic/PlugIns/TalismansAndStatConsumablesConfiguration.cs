// <copyright file="TalismansAndStatConsumablesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="TalismansAndStatConsumablesPlugIn"/>.</summary>
public class TalismansAndStatConsumablesConfiguration
{
    /// <summary>Gets or sets the default per-character maximum extra stat points claimable from stat consumables.</summary>
    public int GlobalStatPointsCap { get; set; } = 5000;

    /// <summary>Gets or sets the shared state file key passed to <see cref="IHnmoStateStore"/>.</summary>
    public string FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets configured talismans/figurines granting passive bonuses while carried in the bag.</summary>
    public List<TalismanDefinitionConfig> Talismans { get; set; } =
    [
        new()
        {
            ItemGroup = 13,
            ItemNumber = 81,
            NameEn = "Guardian Talisman",
            NameVi = "Bùa Hộ Mệnh",
            StackCopies = false,
            MaxStacks = 1,
            BonusExpPercent = 5,
            BonusDefense = 50,
            BonusMaxHp = 150,
        },
        new()
        {
            ItemGroup = 14,
            ItemNumber = 53,
            NameEn = "Fortune Charm",
            NameVi = "Bùa May Mắn",
            StackCopies = false,
            MaxStacks = 1,
            BonusExpPercent = 5,
            BonusZenPercent = 10,
            BonusDamage = 25,
        },
    ];

    /// <summary>Gets or sets configured stat-point consumables.</summary>
    public List<StatConsumableDefinitionConfig> StatConsumables { get; set; } =
    [
        new()
        {
            ItemGroup = 14,
            ItemNumber = 91,
            NameEn = "Stat Scroll (+10)",
            NameVi = "Sách Tiềm Năng (+10)",
            PointsPerUse = 10,
            TargetBucket = "levelUpPoints",
        },
    ];
}
