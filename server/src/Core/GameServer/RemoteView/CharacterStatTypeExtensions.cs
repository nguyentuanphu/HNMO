// <copyright file="CharacterStatTypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Diagnostics.CodeAnalysis;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.Network.Packets;

/// <summary>Converts the stats to which a player can add points.</summary>
public static class CharacterStatTypeExtensions
{
    private static readonly AttributeDefinition[] Definitions = [Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy, Stats.BaseLeadership];

    /// <summary>Gets the stat of the server.</summary>
    /// <param name="type">The stat of the client.</param>
    /// <returns>The stat.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such stat.</exception>
    public static AttributeDefinition GetAttributeDefinition(this CharacterStatAttribute type)
        => type.TryGetAttributeDefinition(out var definition) ? definition : throw new ArgumentOutOfRangeException(nameof(type), type, null);

    /// <summary>Tries to get the stat of the server without throwing for invalid client values.</summary>
    /// <param name="type">The stat of the client.</param>
    /// <param name="definition">The matching stat definition when valid.</param>
    /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
    public static bool TryGetAttributeDefinition(this CharacterStatAttribute type, [NotNullWhen(true)] out AttributeDefinition? definition)
    {
        if ((int)type is >= 0 and var index && index < Definitions.Length)
        {
            definition = Definitions[index];
            return true;
        }

        definition = null;
        return false;
    }

    /// <summary>Gets the stat of the client.</summary>
    /// <param name="definition">The stat of the server.</param>
    /// <returns>The stat.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Players can't add points to it.</exception>
    public static CharacterStatAttribute GetCharacterStatAttribute(this AttributeDefinition definition)
        => Array.IndexOf(Definitions, definition) is >= 0 and var index ? (CharacterStatAttribute)index : throw new ArgumentOutOfRangeException(nameof(definition), definition, null);
}
