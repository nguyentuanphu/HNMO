// <copyright file="RebirthCharacterState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Per-character Rebirth progression entry.</summary>
public sealed class RebirthCharacterState
{
    /// <summary>Gets or sets the completed rebirth count.</summary>
    public int RebirthCount { get; set; }

    /// <summary>Gets or sets the UTC timestamp of the most recent rebirth, if any.</summary>
    public DateTime? LastRebirthAtUtc { get; set; }

    /// <summary>Gets or sets unknown or future fields preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
