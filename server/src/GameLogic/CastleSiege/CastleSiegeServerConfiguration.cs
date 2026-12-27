// <copyright file="CastleSiegeServerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.ComponentModel;
using HNMO.GameLogic.PlugIns.EventRewards;

/// <summary>
/// Defines which game server runs the Castle Siege, and how much damage the sides do to each other.
/// </summary>
public class CastleSiegeServerConfiguration
{
    /// <summary>The highest damage reduction, so that a hit always does some damage.</summary>
    internal const int MaximumDamageReductionPercent = 95;

    /// <summary>
    /// Gets or sets the id of the game server which runs the siege of the season.
    /// </summary>
    /// <remarks>
    /// The battle takes place on this game server only. Registrations, taxes, structures and the treasury are the same
    /// on all game servers of the season. A change applies after a running battle.
    /// When this game server isn't running, the one with the lowest id takes its place.
    /// </remarks>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.CastleSiegeServerConfiguration_GameServerId_Name), Description = nameof(PlugInResources.CastleSiegeServerConfiguration_GameServerId_Description))]
    public byte GameServerId { get; set; }

    /// <summary>
    /// Gets or sets by how many percent the damage between players of different sides is reduced during the battle; 0 switches it off.
    /// </summary>
    /// <remarks>
    /// Settings which were saved before this number existed don't contain it, so they get the default as well.
    /// </remarks>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.CastleSiegeServerConfiguration_OpposingSideDamageReductionPercent_Name), Description = nameof(PlugInResources.CastleSiegeServerConfiguration_OpposingSideDamageReductionPercent_Description))]
    [Range(0, MaximumDamageReductionPercent)]
    public int OpposingSideDamageReductionPercent { get; set; } = 40;

    /// <summary>
    /// Gets or sets an optional extra prize awarded at the end of a Castle Siege battle.
    /// </summary>
    [Browsable(false)]
    public ExtraEventPrize ExtraPrize { get; set; } = new();
}
