// <copyright file="NoticeChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Shows a text of a game master to all players.</summary>
/// <param name="type">The type of the message.</param>
/// <remarks>Missing: the players of the other servers.</remarks>
public abstract class NoticeChatCommandPlugInBase(MessageType type) : MessageChatCommandPlugInBase
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected sealed override async ValueTask HandleMessageAsync(Player player, string message)
        => (await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null).ShowMessage(() => message, type);
}
