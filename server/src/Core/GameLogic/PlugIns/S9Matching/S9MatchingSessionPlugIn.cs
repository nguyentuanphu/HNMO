// <copyright file="S9MatchingSessionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9Matching;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Cleans up Season 9 party and guild matching listings/applications when a player leaves world.</summary>
[Guid("6F1C2B84-0D3A-4E57-9B26-8A4E1C7D3F95")]
[PlugIn]
[Display(Name = nameof(PlugInResources.S9MatchingSessionPlugIn_Name), Description = nameof(PlugInResources.S9MatchingSessionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class S9MatchingSessionPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection
            || currentState == PlayerState.Disconnected
            || currentState == PlayerState.Finished)
        {
            await S9MatchingService.LeaveAsync(player).ConfigureAwait(false);
        }
    }
}
