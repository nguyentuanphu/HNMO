// <copyright file="ChatRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Interfaces;

/// <summary>A stand-in for the rules of HNMO about chatting: no bad words, no other realms, and each game master may do everything.</summary>
public sealed class ChatRules : IChatRules
{
    /// <summary>Gets the only instance.</summary>
    public static ChatRules Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<bool> IsAllowedAsync(Player sender, string message) => new(true);

    /// <inheritdoc />
    public ValueTask<bool> TryWhisperElsewhereAsync(Player sender, string receiverName, string message) => new(false);

    /// <inheritdoc />
    public ValueTask<bool> MayUseAsync(Player player, IChatCommandPlugIn command, string message) => new(true);

    /// <inheritdoc />
    public ValueTask<bool> MayCreateItemAsync(Player player, Item item, string? reason) => new(true);

    /// <inheritdoc />
    public ValueTask NoteCreatedItemAsync(Player player, Item item, string? reason) => default;

    /// <inheritdoc />
    public ValueTask NoteGrantedItemAsync(Player player, Item item, ItemSpecification specification) => default;

    /// <inheritdoc />
    public void NoteRefusal(Player player, IChatCommandPlugIn command, string message)
    {
        // Nothing is noted here.
    }
}
