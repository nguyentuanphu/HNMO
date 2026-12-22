// <copyright file="IShowGuildMasterDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Opens the dialog which asks whether the player wants to be a guild master.
/// </summary>
public interface IShowGuildMasterDialogPlugIn : IViewPlugIn
{
    /// <summary>Opens the dialog.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowGuildMasterDialogAsync();
}
