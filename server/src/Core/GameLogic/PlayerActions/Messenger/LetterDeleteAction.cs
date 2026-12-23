// <copyright file="LetterDeleteAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;

/// <summary>Deletes letters.</summary>
public class LetterDeleteAction
{
    /// <summary>Deletes a letter.</summary>
    /// <param name="player">The player.</param>
    /// <param name="letter">The letter.</param>
    /// <returns>The task.</returns>
    public ValueTask DeleteLetterAsync(Player player, LetterHeader letter) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var letters = player.SelectedCharacter?.Letters;
        var letterIndex = letters?.IndexOf(letter) ?? -1;
        if (letterIndex < 0)
        {
            return;
        }

        letters!.RemoveAt(letterIndex);
        if (await player.PersistenceContext.GetLetterBodyByHeaderIdAsync(letter.Id).ConfigureAwait(false) is { } body)
        {
            await player.PersistenceContext.DeleteAsync(body).ConfigureAwait(false);
        }

        await player.PersistenceContext.DeleteAsync(letter).ConfigureAwait(false);
        player.Show<ILetterDeletedPlugIn>(x => x.LetterDeletedAsync((ushort)letterIndex));
    });
}
