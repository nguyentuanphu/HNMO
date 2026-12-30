// <copyright file="InspectedCharacterSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EquipmentInspect;

using HNMO.Interfaces;

/// <summary>Summary metadata of the inspected target character.</summary>
public sealed record InspectedCharacterSummary
{
    /// <summary>Gets the character name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the character class number.</summary>
    public required byte ClassNumber { get; init; }

    /// <summary>Gets the character class display name.</summary>
    public required string ClassName { get; init; }

    /// <summary>Gets the normal character level.</summary>
    public required int Level { get; init; }

    /// <summary>Gets the master level.</summary>
    public required int MasterLevel { get; init; }

    /// <summary>Gets the reset count.</summary>
    public required int Resets { get; init; }

    /// <summary>Gets the guild identifier, if the character belongs to a guild.</summary>
    public uint? GuildId { get; init; }

    /// <summary>Gets the guild name, if available.</summary>
    public string? GuildName { get; init; }

    /// <summary>Gets the character's position within their guild, if any.</summary>
    public GuildPosition? GuildPosition { get; init; }
}
