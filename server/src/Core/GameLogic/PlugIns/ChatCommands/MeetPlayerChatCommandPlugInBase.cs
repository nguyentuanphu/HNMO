// <copyright file="MeetPlayerChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Brings a game master and a player together.</summary>
/// <param name="isPlayerMoved">If set to <c>true</c>, the player comes to the game master. Otherwise it's the other way round.</param>
/// <remarks>Missing: a map which only exists for an event is another one than the usual map with its number.</remarks>
public abstract class MeetPlayerChatCommandPlugInBase(bool isPlayerMoved) : ChatCommandPlugInBase<TraceChatCommandArgs>
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected sealed override async ValueTask DoHandleCommandAsync(Player player, TraceChatCommandArgs arguments)
    {
        if (await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is not { } other || other == player)
        {
            return;
        }

        var (moved, place) = isPlayerMoved ? (other, player) : (player, other);
        if (place.CurrentMap is { } map)
        {
            GameMasterMove.Start(player, this.Key, moved, GameMasterMove.GetGate(map.Definition, place.Position.X, place.Position.Y));
        }
    }
}
