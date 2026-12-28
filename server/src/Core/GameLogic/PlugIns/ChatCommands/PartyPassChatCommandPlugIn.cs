// <copyright file="PartyPassChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/partypass</c> for party passwords and password joins.</summary>
[Guid("1D9C4B60-3F2A-48E7-A112-8C6F5E4D2099")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyPassChatCommandPlugIn_Name), Description = nameof(PlugInResources.PartyPassChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PartyPassChatCommandArgs))]
public class PartyPassChatCommandPlugIn : ChatCommandPlugInBase<PartyPassChatCommandArgs>
{
    private const string Command = "/partypass";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, PartyPassChatCommandArgs arguments)
    {
        if (PartyOptionsPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Party options feature is disabled.", "Tính năng tùy chọn tổ đội đang tắt."));
            return;
        }

        var action = arguments.Action?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(action))
        {
            await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
            player.ShowMessage(() => player.GetText(
                "Usage: /partypass set <pin> | /partypass off | /partypass join <leader> <pin>",
                "Cách dùng: /partypass set <mật khẩu> | /partypass off | /partypass join <chủ pt> <mật khẩu>"));
            return;
        }

        var (_, message) = action switch
        {
            "set" => await plugIn.SetPasswordAsync(player, arguments.First).ConfigureAwait(false),
            "off" or "clear" => await plugIn.SetPasswordAsync(player, null).ConfigureAwait(false),
            "join" => await plugIn.JoinWithPasswordAsync(player, arguments.First, arguments.Second).ConfigureAwait(false),
            "spot" => await plugIn.SetSpotListingAsync(player, arguments.First).ConfigureAwait(false),
            _ => (false, player.GetText(
                "Usage: /partypass set <pin> | /partypass off | /partypass join <leader> <pin>",
                "Cách dùng: /partypass set <mật khẩu> | /partypass off | /partypass join <chủ pt> <mật khẩu>")),
        };

        player.ShowMessage(() => message);
    }
}
