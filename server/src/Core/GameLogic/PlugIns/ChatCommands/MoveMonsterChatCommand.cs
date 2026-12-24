// <copyright file="MoveMonsterChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Puts a monster to another place.</summary>
/// <remarks>Unconfirmed: each monster of the map can be moved.</remarks>
[Guid("B3DE58F3-B604-4F59-9122-E686AD90BE7B")]
[PlugIn]
[ChatCommandHelp(Command, typeof(MoveMonsterCommandArgs))]
public class MoveMonsterChatCommand : ChatCommandPlugInBase<MoveMonsterCommandArgs>
{
    private const string Command = "/movemonster";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, MoveMonsterCommandArgs arguments)
        => GameMasterMonsters.FindOnMap(player, arguments.Id)?.MoveAsync(new(arguments.X, arguments.Y)) ?? default;
}
