// <copyright file="TalentCharacterState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Per-character Talent progression entry.</summary>
public sealed class TalentCharacterState
{
    /// <summary>Gets or sets unspent talent points.</summary>
    public int AvailablePoints { get; set; }

    /// <summary>Gets or sets allocated talent ranks keyed by talent identifier.</summary>
    public Dictionary<string, int> AllocatedRanks { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets unknown or future fields preserved across JSON round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
