// <copyright file="SaveKeyConfigurationAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>Keeps which keys the client uses.</summary>
public class SaveKeyConfigurationAction
{
    /// <summary>Keeps the keys. They are stored with the next save.</summary>
    /// <param name="player">The player.</param>
    /// <param name="keyConfiguration">The data of the client.</param>
    public void SaveKeyConfiguration(Player player, byte[] keyConfiguration)
    {
        if (player.SelectedCharacter is { } character)
        {
            character.KeyConfiguration = keyConfiguration;
        }
    }
}
