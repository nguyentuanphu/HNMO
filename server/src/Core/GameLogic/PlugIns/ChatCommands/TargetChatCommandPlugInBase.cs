// <copyright file="TargetChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A command of a game master for its own character or that of another player.</summary>
/// <typeparam name="T">The type of the values.</typeparam>
public abstract class TargetChatCommandPlugInBase<T> : ChatCommandPlugInBase<T>
    where T : TargetChatCommandArgs, new()
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected sealed override async ValueTask DoHandleCommandAsync(Player player, T arguments)
    {
        if (await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is { SelectedCharacter: { } character, Attributes: { } attributes } target)
        {
            await this.HandleTargetAsync(player, target, character, attributes, arguments).ConfigureAwait(false);
        }
    }

    /// <summary>Does what the game master wants.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="target">Who is meant.</param>
    /// <param name="character">The character of who is meant.</param>
    /// <param name="attributes">The attributes of this character.</param>
    /// <param name="arguments">The values.</param>
    /// <returns>The task.</returns>
    /// <remarks>Whoever is meant may just work with its own data and wait for this game master. So nothing here may wait for its turn.</remarks>
    protected abstract ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, T arguments);
}
