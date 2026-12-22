// <copyright file="IAddToLetterListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

using HNMO.Interfaces;

/// <summary>
/// Shows the list of letters.
/// </summary>
public interface IAddToLetterListPlugIn : IViewPlugIn
{
    /// <summary>Adds a letter to the list.</summary>
    /// <param name="letter">The letter without its text.</param>
    /// <param name="index">The place in the list.</param>
    /// <param name="newLetter">If set to <c>true</c>, it arrived just now.</param>
    /// <returns>The task.</returns>
    ValueTask AddToLetterListAsync(LetterHeader letter, ushort index, bool newLetter);
}
