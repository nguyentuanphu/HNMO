// <copyright file="RebirthStateDocument.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Versioned JSON state document for the Rebirth system stored under <c>endgame.rebirth</c>.</summary>
public sealed class RebirthStateDocument
{
    /// <summary>Gets or sets the document schema version.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the last UTC update timestamp.</summary>
    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>Gets or sets per-character Rebirth progression keyed by character ID (<c>"N"</c> format).</summary>
    public Dictionary<string, RebirthCharacterState> Characters { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets unknown or future top-level fields preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
