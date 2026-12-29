// <copyright file="EndgameSystemConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Configuration for a single optional endgame system. Disabled by default across all realms.</summary>
public sealed class EndgameSystemConfiguration
{
    /// <summary>Gets or sets a value indicating whether the system is enabled. Forced off on Classic regardless of this value.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the configuration schema version.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets unknown or future configuration properties preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
