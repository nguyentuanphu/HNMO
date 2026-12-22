// <copyright file="IShowGuildCreationDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Opens the dialog for creating a guild.
/// </summary>
public interface IShowGuildCreationDialogPlugIn : IViewPlugIn
{
    /// <summary>Opens the dialog.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowGuildCreationDialogAsync();
}
