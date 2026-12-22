// <copyright file="ILetterSendResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Shows the result of sending a letter.
/// </summary>
public interface ILetterSendResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="success">The result.</param>
    /// <param name="letterId">The number of the letter, which the client has given.</param>
    /// <returns>The task.</returns>
    ValueTask LetterSendResultAsync(LetterSendSuccess success, uint letterId);
}
