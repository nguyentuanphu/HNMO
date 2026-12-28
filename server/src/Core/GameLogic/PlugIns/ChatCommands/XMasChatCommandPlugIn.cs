// <copyright file="XMasChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/xmas</c> for Christmas event status.</summary>
[Guid("8B2E0A55-4D63-4192-9F73-0B4C5D6E7F44")]
[PlugIn]
[Display(Name = nameof(PlugInResources.XMasChatCommandPlugIn_Name), Description = nameof(PlugInResources.XMasChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class XMasChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/xmas";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (S6EventsPlugIn.Find(player.GameContext) is not { } plugIn || !plugIn.IsXMasWindowActive(player.GameContext.Clock.UtcNow))
        {
            player.ShowMessage(() => player.GetText("Christmas event is not active.", "Sự kiện Giáng Sinh hiện không mở."));
            return default;
        }

        player.ShowMessage(() => player.GetText("Christmas event is active! Visit Santa Village NPCs (#465..#477).", "Sự kiện Giáng Sinh đang mở! Hãy gặp các NPC Làng Tuyết (#465..#477)."));
        return default;
    }
}
