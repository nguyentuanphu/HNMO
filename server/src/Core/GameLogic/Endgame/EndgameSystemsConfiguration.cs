// <copyright file="EndgameSystemsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Aggregates feature-gate configuration for Runes, Talents, Crowns, and Rebirth. All systems default to disabled.</summary>
public sealed class EndgameSystemsConfiguration
{
    /// <summary>Gets or sets the Runes system configuration.</summary>
    public EndgameSystemConfiguration Runes { get; set; } = new();

    /// <summary>Gets or sets the Talents system configuration.</summary>
    public EndgameSystemConfiguration Talents { get; set; } = new();

    /// <summary>Gets or sets the Crowns system configuration.</summary>
    public EndgameSystemConfiguration Crowns { get; set; } = new();

    /// <summary>Gets or sets the Rebirth system configuration.</summary>
    public EndgameSystemConfiguration Rebirth { get; set; } = new();

    /// <summary>Gets or sets unknown or future properties preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Gets the configuration object for the specified <paramref name="system"/>.</summary>
    /// <param name="system">The endgame system.</param>
    /// <returns>The system configuration.</returns>
    public EndgameSystemConfiguration Get(EndgameSystem system) => system switch
    {
        EndgameSystem.Runes => this.Runes,
        EndgameSystem.Talents => this.Talents,
        EndgameSystem.Crowns => this.Crowns,
        EndgameSystem.Rebirth => this.Rebirth,
        _ => throw new ArgumentOutOfRangeException(nameof(system), system, "Unknown endgame system."),
    };
}
