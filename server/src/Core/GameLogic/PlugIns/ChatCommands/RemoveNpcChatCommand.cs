// <copyright file="RemoveNpcChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Takes an NPC or a monster off the map.</summary>
/// <remarks>Unconfirmed: it doesn't come back until the map starts anew.</remarks>
[Guid("34FAAD0A-FCA4-42E2-8F37-CEF48783BD78")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RemoveNpcChatCommand_Name), Description = nameof(PlugInResources.RemoveNpcChatCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(IdCommandArgs))]
public class RemoveNpcChatCommand : ChatCommandPlugInBase<IdCommandArgs>
{
    private const string Command = "/removenpc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, IdCommandArgs arguments)
    {
        if (player.CurrentMap is { } map && GameMasterMonsters.FindInSight<NonPlayerCharacter>(player, arguments.Id) is { } npc)
        {
            await map.RemoveAsync(npc).ConfigureAwait(false);
            (npc as IDisposable)?.Dispose();
            Show(player, () => PlayerMessage.NpcRemovedById, arguments.Id);
        }
        else
        {
            Show(player, () => PlayerMessage.NpcNotFoundById, arguments.Id);
        }
    }
}
