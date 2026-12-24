// <copyright file="ShowNpcIdsChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Shows a game master the numbers of the NPCs and monsters in sight, above each of them.</summary>
[Guid("498D0205-388F-410A-A7C7-49069A64D3A9")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Name), Description = nameof(PlugInResources.ShowNpcIdsChatCommand_ShowNpcIdsChatCommand_Description), ResourceType = typeof(PlugInResources))]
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
        foreach (var npc in npcs.Where(x => GameMasterMonsters.IsInSight(player, x)).OrderBy(x => x.Id))
        {
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(npc.Id.ToString(CultureInfo.InvariantCulture), npc));
        }

        return default;
    }
}
