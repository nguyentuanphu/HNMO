// <copyright file="ShowMessageToAllWhenPlayerEnteredWorldPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Tells all players when somebody comes into the world.</summary>
/// <remarks>Unconfirmed: the message is blue, the player reads it too, and bots come without one.</remarks>
[Guid("12784A17-1085-408E-99CE-5233FDA2B177")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Name), Description = nameof(PlugInResources.ShowMessageToAllWhenPlayerEnteredWorldPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ShowMessageToAllWhenPlayerEnteredWorldPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld && player.Account?.IsBot is not true)
        {
            var name = player.Name;
            (await player.GameContext.GetPlayersAsync().ConfigureAwait(false))
                .Where(x => x.SelectedCharacter is not null)
                .ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerEnteredGameMessage, name), MessageType.BlueNormal);
        }
    }
}
