// <copyright file="NoticeChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Shows a text of a game master to all players.</summary>
/// <param name="type">The type of the message.</param>
/// <remarks>Missing: the players of the other servers.</remarks>
public abstract class NoticeChatCommandPlugInBase(MessageType type) : IChatCommandPlugIn
{
    /// <inheritdoc />
    public abstract string Key { get; }

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        var text = command[this.Key.Length..].Trim();
        if (text.Length == 0)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.CommandExtensionsInvalidArgumentCount, 1, 0));
            return;
        }

        (await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null).ShowMessage(() => text, type);
    }
}
