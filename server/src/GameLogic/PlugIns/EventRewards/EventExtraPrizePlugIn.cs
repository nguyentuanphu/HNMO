// <copyright file="EventExtraPrizePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventRewards;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Delivers deferred extra event prizes queued in <see cref="EventRewardLedger"/> when a character enters the world.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EventExtraPrizePlugIn_Name), Description = nameof(PlugInResources.EventExtraPrizePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D47F9B21-6C38-4A5E-91D2-8B4E0C7A53F1")]
public sealed class EventExtraPrizePlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        await EventExtraPrizeService.DeliverWaitingAsync(player, announce: true).ConfigureAwait(false);
    }
}
