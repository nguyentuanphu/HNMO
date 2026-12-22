// <copyright file="INpcDialogClosedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

using HNMO.DataModel.Configuration;

/// <summary>
/// Shows that a dialog with an NPC is closed.
/// </summary>
public interface INpcDialogClosedPlugIn : IViewPlugIn
{
    /// <summary>Shows that the dialog is closed.</summary>
    /// <param name="npc">The NPC.</param>
    /// <returns>The task.</returns>
    ValueTask DialogClosedAsync(MonsterDefinition npc);
}
