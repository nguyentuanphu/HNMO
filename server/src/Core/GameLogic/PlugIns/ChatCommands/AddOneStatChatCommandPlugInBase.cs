// <copyright file="AddOneStatChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Adds free points to a stat which the command itself names.</summary>
/// <param name="stat">The short name of the stat.</param>
public abstract class AddOneStatChatCommandPlugInBase(string stat) : ChatCommandPlugInBase<AddSingleStatChatCommandArgs>
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected sealed override ValueTask DoHandleCommandAsync(Player player, AddSingleStatChatCommandArgs arguments)
        => AddStatChatCommandPlugIn.AddAsync(player, stat, arguments.Amount);
}
