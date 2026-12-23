// <copyright file="LetterReadRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;
using Microsoft.Extensions.Logging;

/// <summary>Opens letters.</summary>
public class LetterReadRequestAction
{
    /// <summary>Opens a letter.</summary>
    /// <param name="player">The player.</param>
    /// <param name="letterIndex">The place of the letter in the list.</param>
    /// <returns>The task.</returns>
    public ValueTask ReadRequestAsync(Player player, ushort letterIndex) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.SelectedCharacter?.Letters is not { } letters || letters.Count <= letterIndex)
        {
            return;
        }

        var letter = letters[letterIndex];
        if (await player.PersistenceContext.GetLetterBodyByHeaderIdAsync(letter.Id).ConfigureAwait(false) is not { } body)
        {
            player.Logger.LogWarning("The letter {Id} has no content.", letter.Id);
            return;
        }

        letter.ReadFlag = true;
        player.Show<IShowLetterPlugIn>(x => x.ShowLetterAsync(body));
    });
}
