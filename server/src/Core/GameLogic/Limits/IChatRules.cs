// <copyright file="IChatRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>The rules of HNMO about chatting.</summary>
public interface IChatRules
{
    /// <summary>Checks a message for bad words, and whether the player writes too fast. If so, the player is told.</summary>
    /// <param name="sender">The player.</param>
    /// <param name="message">The message.</param>
    /// <returns><c>false</c> if nobody may see the message.</returns>
    ValueTask<bool> IsAllowedAsync(Player sender, string message);

    /// <summary>Gives a whispered message to somebody who isn't on this server: in another realm, or later. The sender is told about it.</summary>
    /// <param name="sender">The player.</param>
    /// <param name="receiverName">The name of the other one.</param>
    /// <param name="message">The message.</param>
    /// <returns><c>false</c> if the message goes nowhere, and the sender doesn't know it yet.</returns>
    ValueTask<bool> TryWhisperElsewhereAsync(Player sender, string receiverName, string message);

    /// <summary>Checks whether a game master has the permission for a command, and gives the command what it needs for its own checks. If not, the player is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="command">The command.</param>
    /// <param name="message">The whole message.</param>
    /// <returns><c>false</c> if the command may not be used.</returns>
    ValueTask<bool> MayUseAsync(Player player, IChatCommandPlugIn command, string message);

    /// <summary>Checks whether a game master may make an item now. If not, it is told.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="item">The item.</param>
    /// <param name="reason">Why it's made.</param>
    /// <returns><c>false</c> if it isn't allowed.</returns>
    ValueTask<bool> MayCreateItemAsync(Player player, Item item, string? reason);

    /// <summary>Writes down that a game master has made an item.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="item">The item in its bag.</param>
    /// <param name="reason">Why it was made.</param>
    /// <returns>The task.</returns>
    ValueTask NoteCreatedItemAsync(Player player, Item item, string? reason);

    /// <summary>Writes down that an administrator gives an item to a player. It's called before the item is in the bag.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item, which has its serial number. If it can't be put into the bag then, there is a note without an item.</param>
    /// <param name="specification">What was asked for, with who gave it and why. If it isn't said whether the item is bound, the settings for gifts decide.</param>
    /// <returns>The task.</returns>
    ValueTask NoteGrantedItemAsync(Player player, Item item, ItemSpecification specification);

    /// <summary>Notes that somebody who isn't a game master has tried a command for them.</summary>
    /// <param name="player">The player.</param>
    /// <param name="command">The command.</param>
    /// <param name="message">The whole message.</param>
    void NoteRefusal(Player player, IChatCommandPlugIn command, string message);
}
