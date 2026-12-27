// <copyright file="BlossomChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Handles <c>/blossom</c> for Cherry Blossom branch exchange.</summary>
[Guid("3E2C9A44-6B7D-4D23-912A-7C8E9F0B1234")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BlossomChatCommandPlugIn_Name), Description = nameof(PlugInResources.BlossomChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class BlossomChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/blossom";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (S6EventsPlugIn.Find(player.GameContext) is not { Configuration.CherryBlossomEnabled: true })
        {
            player.ShowMessage(() => player.GetText("Cherry Blossom event is disabled.", "Sự kiện Hoa Anh Đào đang tắt."));
            return default;
        }

        player.ShowMessage(() => player.GetText("Bring Cherry Blossom Branches to NPC #450 to exchange (10/50/255).", "Mang Cành Hoa Anh Đào đến NPC #450 để đổi thưởng (10/50/255)."));
        return default;
    }
}
