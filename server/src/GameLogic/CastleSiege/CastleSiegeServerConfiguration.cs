// <copyright file="CastleSiegeServerConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>
/// Defines which game server runs the Castle Siege.
/// </summary>
public class CastleSiegeServerConfiguration
{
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
}
