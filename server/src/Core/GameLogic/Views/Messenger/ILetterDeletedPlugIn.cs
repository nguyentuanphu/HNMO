// <copyright file="ILetterDeletedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows that a letter is gone.
/// </summary>
public interface ILetterDeletedPlugIn : IViewPlugIn
{
    /// <summary>Removes the letter from the list.</summary>
    /// <param name="letterIndex">The place in the list.</param>
    /// <returns>The task.</returns>
    ValueTask LetterDeletedAsync(ushort letterIndex);
}
