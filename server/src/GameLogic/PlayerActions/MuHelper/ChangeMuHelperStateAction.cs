// <copyright file="ChangeMuHelperStateAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MuHelper;

using HNMO.GameLogic.MuHelper;

/// <summary>
/// Action to change the MU Helper state.
/// </summary>
public class ChangeMuHelperStateAction
{
    /// <summary>
    /// Tries to change the state of the MU Helper to the specified status.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="status">status to be set.</param>
    public async ValueTask ChangeHelperStateAsync(Player player, MuHelperStatus status)
    {
        if (status == MuHelperStatus.Disabled)
        {
            // Stopping is always possible, also when the host turned the feature off while the helper is running.
            await player.MuHelper.StopAsync().ConfigureAwait(false);
            return;
        }

        var configuration = player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration;

        if (configuration is not { Enabled: true })
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperIsDisabled)).ConfigureAwait(false);
            return;
        }

        switch (status)
        {
            case MuHelperStatus.Enabled:
                await player.MuHelper.TryStartAsync().ConfigureAwait(false);
                break;
            default: // unknown
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperCantHandleStatus), status).ConfigureAwait(false);
                break;
        }
    }
}