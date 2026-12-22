// <copyright file="IShowDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Opens dialogs of the client.
/// </summary>
public interface IShowDialogPlugIn : IViewPlugIn
{
    /// <summary>Opens a dialog.</summary>
    /// <param name="categoryNumber">The number of the category.</param>
    /// <param name="dialogNumber">The number of the dialog in its category.</param>
    /// <returns>The task.</returns>
    ValueTask ShowDialogAsync(byte categoryNumber, byte dialogNumber);
}
