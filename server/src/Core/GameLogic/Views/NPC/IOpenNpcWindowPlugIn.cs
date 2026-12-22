// <copyright file="IOpenNpcWindowPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

using HNMO.DataModel.Configuration;

/// <summary>
/// Opens windows of NPCs.
/// </summary>
public interface IOpenNpcWindowPlugIn : IViewPlugIn
{
    /// <summary>Opens a window.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The task.</returns>
    ValueTask OpenNpcWindowAsync(NpcWindow window);
}
