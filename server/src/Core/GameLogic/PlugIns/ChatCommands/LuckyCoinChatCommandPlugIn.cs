// <copyright file="LuckyCoinChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Handles <c>/luckycoin</c> for Delgado Lucky Coin exchange.</summary>
[Guid("4F3D0B55-7C8E-4E34-923B-8D9F0A1C2345")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LuckyCoinChatCommandPlugIn_Name), Description = nameof(PlugInResources.LuckyCoinChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class LuckyCoinChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/luckycoin";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (S6EventsPlugIn.Find(player.GameContext) is not { Configuration.LuckyCoinEnabled: true })
        {
            player.ShowMessage(() => player.GetText("Lucky Coin exchange is disabled.", "Đổi Đồng Xu May Mắn đang tắt."));
            return default;
        }

        player.ShowMessage(() => player.GetText("Bring Lucky Coins to Delgado (NPC #478) to exchange (10/20/30).", "Mang Đồng Xu May Mắn đến Delgado (NPC #478) để đổi thưởng (10/20/30)."));
        return default;
    }
}
