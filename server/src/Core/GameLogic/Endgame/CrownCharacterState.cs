// <copyright file="CrownCharacterState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Per-character Crown progression entry.</summary>
public sealed class CrownCharacterState
{
    /// <summary>Gets or sets unlocked crown identifiers.</summary>
    public List<string> UnlockedCrownIds { get; set; } = [];

    /// <summary>Gets or sets the currently equipped crown identifier, if any.</summary>
    public string? EquippedCrownId { get; set; }

    /// <summary>Gets or sets unknown or future fields preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
