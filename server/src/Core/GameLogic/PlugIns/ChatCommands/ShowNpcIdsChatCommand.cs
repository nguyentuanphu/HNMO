// <copyright file="ShowNpcIdsChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Tells a game master the numbers of the NPCs and monsters around.</summary>
/// <remarks>Unconfirmed: the text, and that it is written into the chat.</remarks>
[Guid("498D0205-388F-410A-A7C7-49069A64D3A9")]
[PlugIn]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ShowNpcIdsChatCommand : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/showids";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        var npcs = player.CurrentMap?.GetObjects().OfType<NonPlayerCharacter>() ?? [];
        foreach (var npc in npcs.Where(x => NpcAttack.IsInRange(player.Position, x.Position, player.InfoRange)).OrderBy(x => x.Id))
        {
            player.ShowMessage(() => $"{npc.Id}: {npc.Definition.Designation} ({npc.Definition.Number})");
        }

        return default;
    }
}
