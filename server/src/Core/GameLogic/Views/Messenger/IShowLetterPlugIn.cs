// <copyright file="IShowLetterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the text of letters.
/// </summary>
public interface IShowLetterPlugIn : IViewPlugIn
{
    /// <summary>Shows a letter.</summary>
    /// <param name="letterBody">The letter.</param>
    /// <returns>The task.</returns>
    ValueTask ShowLetterAsync(LetterBody letterBody);
}
