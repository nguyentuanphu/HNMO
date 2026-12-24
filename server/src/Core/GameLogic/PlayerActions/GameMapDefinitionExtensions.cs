// <copyright file="GameMapDefinitionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Diagnostics.CodeAnalysis;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Extensions for the definition of a map.</summary>
public static class GameMapDefinitionExtensions
{
    private const int Atlans = 7;
    private const byte MountGroup = 13;
    private const short Uniria = 2;
    private const short Dinorant = 3;

    /// <summary>Checks whether a player has what a map asks for.</summary>
    /// <param name="gameMapDefinition">The map.</param>
    /// <param name="player">The player.</param>
    /// <param name="errorMessage">What is missing.</param>
    /// <returns><c>true</c> if something is missing.</returns>
    /// <remarks>Unconfirmed: the text, which names the first missing value.</remarks>
    public static bool TryGetRequirementError(this GameMapDefinition gameMapDefinition, Player player, [MaybeNullWhen(false)] out string errorMessage)
    {
        if (gameMapDefinition.Number == Atlans && player.Inventory?.GetItem(EquipmentSlots.PetSlot)?.Definition is { Group: MountGroup, Number: Uniria or Dinorant })
        {
            errorMessage = player.GetText(() => PlayerMessage.AtlansNoRiding);
            return true;
        }

        var missing = gameMapDefinition.MapRequirements.FirstOrDefault(x => x.Attribute is { } attribute && !(player.Attributes?[attribute] >= x.MinimumValue));
        errorMessage = missing is null ? null : player.GetText(() => string.Format(PlayerMessage.Culture, PlayerMessage.MissingMapRequirement, missing.Attribute!.Designation));
        return missing is not null;
    }
}
