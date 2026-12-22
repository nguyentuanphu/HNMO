// <copyright file="ILegacyQuestStateDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

/// <summary>
/// Opens the dialog of the old quests.
/// </summary>
public interface ILegacyQuestStateDialogPlugIn : IViewPlugIn
{
    /// <summary>Shows the dialog with the current state.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowAsync();
}
