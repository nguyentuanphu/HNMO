// <copyright file="RequestCharacterListAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.Views.Character;

/// <summary>Shows the characters of the account.</summary>
public class RequestCharacterListAction
{
    /// <summary>Shows the characters. Before the login, and in the world, nothing happens.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask RequestCharacterListAsync(Player player)
    {
        if (player.PlayerState.CurrentState == PlayerState.CharacterSelection
            || await player.PlayerState.TryAdvanceFromAsync([PlayerState.Authenticated], PlayerState.CharacterSelection).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IShowCharacterListPlugIn>(x => x.ShowCharacterListAsync()).ConfigureAwait(false);
        }
    }
}
