// <copyright file="IChatCommandListViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

using HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>
/// Shows which commands the player can use.
/// </summary>
public interface IChatCommandListViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the commands.</summary>
    /// <param name="commands">The commands.</param>
    /// <returns>The task.</returns>
    ValueTask ShowChatCommandListAsync(IReadOnlyCollection<ChatCommandInfo> commands);
}
