// <copyright file="ChangeMuHelperStateAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MuHelper;

using System.Globalization;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Properties;

/// <summary>Starts or stops the helper of the client.</summary>
public class ChangeMuHelperStateAction
{
    /// <summary>Starts or stops the helper.</summary>
    /// <param name="player">The player.</param>
    /// <param name="status">What the player wants.</param>
    /// <returns>The task.</returns>
    /// <remarks>As before, a running helper can't be stopped here after the feature was switched off. It stops with the map.</remarks>
    public async ValueTask ChangeHelperStateAsync(Player player, MuHelperStatus status)
    {
        if (new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration is not { Enabled: true })
        {
            player.ShowMessage(() => PlayerMessage.MuHelperIsDisabled);
            return;
        }

        switch (status)
        {
            case MuHelperStatus.Enabled:
                await player.MuHelper.TryStartAsync().ConfigureAwait(false);
                break;
            case MuHelperStatus.Disabled:
                await player.MuHelper.StopAsync().ConfigureAwait(false);
                break;
            default:
                player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MuHelperCantHandleStatus, status));
                break;
        }
    }
}
