// <copyright file="RuneCharacterState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Per-character Rune progression entry.</summary>
public sealed class RuneCharacterState
{
    /// <summary>Gets or sets unlocked rune identifiers.</summary>
    public List<string> UnlockedRuneIds { get; set; } = [];

    /// <summary>Gets or sets equipped rune identifiers keyed by slot name.</summary>
    public Dictionary<string, string> EquippedBySlot { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets unknown or future fields preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
