// <copyright file="FixedItemOptionsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="FixedItemOptionsPlugIn"/>.</summary>
public class FixedItemOptionsConfiguration
{
    /// <summary>Gets or sets a value indicating whether configured rules apply when the plug-in is active.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the list of admin-defined fixed item option rules.</summary>
    public List<FixedItemOptionRule> Rules { get; set; } =
    [
        new()
        {
            Id = "event_swords_luck",
            Enabled = true,
            Label = "Event/Box Swords Always Luck",
            ItemGroup = 0,
            ItemNumber = -1,
            SourceFilter = "box_event",
            MapNumber = -1,
            PinSkill = false,
            PinLuck = true,
        },
        new()
        {
            Id = "kris_sample",
            Enabled = false,
            Label = "Kris Always Luck + Opt+4",
            ItemGroup = 0,
            ItemNumber = 0,
            SourceFilter = "all",
            MapNumber = -1,
            PinSkill = false,
            PinLuck = true,
            MinOptionLevel = 1,
        },
    ];

    /// <summary>Gets or sets a value indicating whether numbers in <see cref="FixedItemOptionRule.ForcedExcellentBits"/> were already converted.</summary>
    public bool AreExcellentBitsConverted { get; set; } = true;
}
