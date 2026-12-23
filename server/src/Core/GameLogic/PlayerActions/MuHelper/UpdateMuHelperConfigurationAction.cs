// <copyright file="UpdateMuHelperConfigurationAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MuHelper;

using HNMO.GameLogic.Views.MuHelper;

/// <summary>Keeps the settings which the client has for its helper.</summary>
public class UpdateMuHelperConfigurationAction
{
    /// <summary>Keeps the settings as they are, and sends them back. They are stored with the next save.</summary>
    /// <param name="player">The player.</param>
    /// <param name="data">The settings. The caller can use the memory again afterwards.</param>
    /// <returns>The task.</returns>
    public ValueTask SaveDataAsync(Player player, Memory<byte> data)
    {
        if (player.SelectedCharacter is { } character)
        {
            var settings = data.ToArray();
            character.MuHelperConfiguration = settings;
            player.Show<IMuHelperConfigurationUpdatePlugIn>(x => x.UpdateMuHelperConfigurationAsync(settings));
        }

        return default;
    }
}
