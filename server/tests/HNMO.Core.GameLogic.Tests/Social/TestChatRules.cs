// <copyright file="TestChatRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Social;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Interfaces;

/// <summary>Rules about chatting which log what they are asked.</summary>
internal sealed class TestChatRules : IChatRules
{
    /// <summary>Gets what was asked.</summary>
    public List<string> Log { get; } = [];

    /// <summary>Gets or sets a value indicating whether the answers are yes.</summary>
    public bool Answer { get; set; } = true;

    /// <summary>Gets or sets what happens while an item is written down which somebody gets.</summary>
    public Func<Player, Item, ValueTask>? WhileGranting { get; set; }

    /// <inheritdoc />
    public ValueTask<bool> IsAllowedAsync(Player sender, string message) => this.Note($"allowed {sender.Name} {message}");

    /// <inheritdoc />
    public ValueTask<bool> TryWhisperElsewhereAsync(Player sender, string receiverName, string message) => this.Note($"whisper {sender.Name} {receiverName} {message}");

    /// <inheritdoc />
    public ValueTask<bool> MayUseAsync(Player player, IChatCommandPlugIn command, string message) => this.Note($"use {player.Name} {command.Key} {message}");

    /// <inheritdoc />
    public void NoteRefusal(Player player, IChatCommandPlugIn command, string message) => this.Log.Add($"refused {player.Name} {command.Key} {message}");

    /// <inheritdoc />
    public ValueTask<bool> MayCreateItemAsync(Player player, Item item, string? reason) => this.Note($"create {player.Name} {item.Definition?.Number} {reason}");

    /// <inheritdoc />
    public async ValueTask NoteCreatedItemAsync(Player player, Item item, string? reason) => await this.Note($"created {player.Name} {item.ItemSlot} {reason}").ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask NoteGrantedItemAsync(Player player, Item item, ItemSpecification specification)
    {
        await this.Note($"granted {player.Name} {item.Serial is not null} {player.Inventory!.Items.Contains(item)} {specification.GrantedBy} {specification.GrantReason} {specification.Bound}").ConfigureAwait(false);
        if (this.WhileGranting is { } action)
        {
            await action(player, item).ConfigureAwait(false);
        }
    }

    private ValueTask<bool> Note(string entry)
    {
        this.Log.Add(entry);
        return new(this.Answer);
    }
}
