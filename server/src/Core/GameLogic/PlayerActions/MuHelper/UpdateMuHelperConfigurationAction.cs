// <copyright file="UpdateMuHelperConfigurationAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MuHelper;

using HNMO.GameLogic.MuHelper;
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
            var rawSettings = data.ToArray();
            var effectiveSettings = rawSettings;
            var cfg = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration;
            if (cfg?.FeatureModes is { } modes)
            {
                var vipTier = AutoPlayFeatureModes.GetVipTier(player);
                effectiveSettings = modes.SanitizeConfigurationBlob(rawSettings, vipTier, cfg.HigherVipMinLevel, out _);
            }

            // Preserve the player's saved settings untouched so VIP expiry never wipes them.
            character.MuHelperConfiguration = rawSettings;
            player.Show<IMuHelperConfigurationUpdatePlugIn>(x => x.UpdateMuHelperConfigurationAsync(effectiveSettings));
        }

        return default;
    }
}
