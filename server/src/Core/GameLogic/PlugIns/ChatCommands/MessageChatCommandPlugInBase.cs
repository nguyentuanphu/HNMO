// <copyright file="MessageChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>A command whose only value is a text, which can have spaces.</summary>
public abstract class MessageChatCommandPlugInBase : IChatCommandPlugIn
{
    /// <inheritdoc />
    public abstract string Key { get; }

    /// <inheritdoc />
    public virtual CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public ValueTask HandleCommandAsync(Player player, string command)
    {
        var text = command[this.Key.Length..].Trim();
        if (text.Length == 0)
        {
            this.RefuseEmpty(player);
            return default;
        }

        return this.HandleMessageAsync(player, text);
    }

    /// <summary>Handles the text.</summary>
    /// <param name="player">The player who has written it.</param>
    /// <param name="message">The text without spaces around it; it's never empty.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask HandleMessageAsync(Player player, string message);

    /// <summary>Tells the player that there is no text.</summary>
    /// <param name="player">The player.</param>
    protected virtual void RefuseEmpty(Player player)
        => player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.CommandExtensionsInvalidArgumentCount, 1, 0));
}
