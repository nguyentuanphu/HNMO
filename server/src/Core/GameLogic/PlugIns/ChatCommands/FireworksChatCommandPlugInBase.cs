// <copyright file="FireworksChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Views.Character;

/// <summary>Shows fireworks to everybody who sees the game master.</summary>
/// <param name="effect">The kind of fireworks.</param>
public abstract class FireworksChatCommandPlugInBase(ItemDropEffect effect) : ChatCommandPlugInBase<CoordinatesCommandArgs>
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected sealed override ValueTask DoHandleCommandAsync(Player player, CoordinatesCommandArgs arguments)
        => player.ForEachWorldObserverAsync<IShowItemDropEffectPlugIn>(x => x.ShowEffectAsync(effect, new(arguments.X, arguments.Y)), true);
}
