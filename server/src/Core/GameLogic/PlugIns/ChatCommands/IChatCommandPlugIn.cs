// <copyright file="IChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;

/// <summary>A command which a player writes into the chat. Its key is its first word, with the slash.</summary>
[Guid("6CABB847-AE91-4F2B-9FD2-296990950EA3")]
[PlugInPoint("Chat commands", "Does what players write as commands into the chat.")]
public interface IChatCommandPlugIn : IStrategyPlugIn<string>
{
    /// <summary>Gets the lowest status of a character which may use the command.</summary>
    CharacterStatus MinCharacterStatusRequirement { get; }

    /// <summary>Does what the player wants.</summary>
    /// <param name="player">The player.</param>
    /// <param name="command">The whole message.</param>
    /// <returns>The task.</returns>
    ValueTask HandleCommandAsync(Player player, string command);
}
