// <copyright file="FocusCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.Views.Character;

/// <summary>Marks a character in the list.</summary>
public class FocusCharacterAction
{
    /// <summary>Marks a character. If the account doesn't have it, nothing happens.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The task.</returns>
    public ValueTask FocusCharacterAsync(Player player, string characterName)
        => player.PlayerState.CurrentState == PlayerState.CharacterSelection && player.Account?.Characters.FirstOrDefault(x => x.Name == characterName) is { } character
            ? player.InvokeViewPlugInAsync<ICharacterFocusedPlugIn>(x => x.CharacterFocusedAsync(character))
            : default;
}
