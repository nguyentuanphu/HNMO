// <copyright file="StatNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;

/// <summary>The short names of the stats in commands.</summary>
internal static class StatNames
{
    /// <summary>Finds a stat of a character by its short name.</summary>
    /// <param name="player">The player with the character.</param>
    /// <param name="name">The short name.</param>
    /// <param name="error">Gets what makes the text with a place for the name, if there is no such stat.</param>
    /// <returns>The stat; <c>null</c> if there is none.</returns>
    public static StatAttributeDefinition? Find(Player player, string name, out Func<string> error)
    {
        var attribute = name.ToUpperInvariant() switch
        {
            "STR" => Stats.BaseStrength,
            "AGI" => Stats.BaseAgility,
            "VIT" => Stats.BaseVitality,
            "ENE" => Stats.BaseEnergy,
            "CMD" => Stats.BaseLeadership,
            _ => null,
        };
        error = () => attribute is null ? PlayerMessage.UnknownAttribute : PlayerMessage.CharacterHasNoStatAttribute;
        return attribute is null ? null : player.SelectedCharacter?.CharacterClass?.GetStatAttribute(attribute);
    }

    /// <summary>Gets the highest value of a stat.</summary>
    /// <param name="stat">The stat.</param>
    /// <returns>The value.</returns>
    /// <remarks>Unconfirmed: a stat without a maximum ends where the client can't show it any more.</remarks>
    public static int GetMaximum(StatAttributeDefinition stat) => stat.Attribute?.MaximumValue is { } value and < ushort.MaxValue ? (int)value : ushort.MaxValue;
}
