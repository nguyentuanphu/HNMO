// <copyright file="IShowMessageOfObjectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

/// <summary>
/// Shows what an object says.
/// </summary>
public interface IShowMessageOfObjectPlugIn : IViewPlugIn
{
    /// <summary>Shows a message above the object.</summary>
    /// <param name="message">The message.</param>
    /// <param name="sender">The object which says it.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMessageOfObjectAsync(string message, IIdentifiable sender);
}
