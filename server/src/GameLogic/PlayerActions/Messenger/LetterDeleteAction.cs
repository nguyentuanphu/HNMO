// <copyright file="LetterDeleteAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Action to delete a letter.
/// </summary>
public class LetterDeleteAction
{
    /// <summary>
    /// Deletes the letter.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="letter">The letter.</param>
    public async ValueTask DeleteLetterAsync(Player player, LetterHeader letter)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (player.SelectedCharacter is not { } character || character.Letters is not { } letters)
        {
            player.Logger.LogWarning("no character selected, player {0}", player);
            return;
        }

        var letterIndex = letters.IndexOf(letter);
        if (letterIndex < 0)
        {
            player.Logger.LogWarning("Letter not found for deletion, player {0}", character.Name);
            return;
        }

        // Before the header is removed from the letters: loading the body resolves its header, which must not be a deleted one.
        await DeleteBodyAsync(player.PersistenceContext, letter).ConfigureAwait(false);
        letters.RemoveAt(letterIndex);
        await player.InvokeViewPlugInAsync<ILetterDeletedPlugIn>(p => p.LetterDeletedAsync((ushort)letterIndex)).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the body of a letter with the appearance of its sender.
    /// </summary>
    /// <remarks>
    /// The body references the header, and the database doesn't delete it together with the header. So a header which is
    /// deleted alone fails the save of the player if the body wasn't loaded, or leaves the body behind if it was.
    /// </remarks>
    /// <param name="context">The persistence context of the player.</param>
    /// <param name="letter">The letter.</param>
    /// <returns>A task.</returns>
    internal static async ValueTask DeleteBodyAsync(IPlayerContext context, LetterHeader letter)
    {
        if (await context.GetLetterBodyByHeaderIdAsync(letter.Id).ConfigureAwait(false) is { } letterBody)
        {
            await context.DeleteAsync(letterBody).ConfigureAwait(false);
        }
    }
}