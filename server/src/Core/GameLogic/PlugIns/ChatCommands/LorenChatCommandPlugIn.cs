// <copyright file="LorenChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Handles <c>/loren</c> for Loren Deep schedule and status.</summary>
[Guid("5F4B2C18-7A3D-48B9-92E1-4C5D6E7F8A11")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LorenChatCommandPlugIn_Name), Description = nameof(PlugInResources.LorenChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class LorenChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/loren";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (S6EventsPlugIn.Find(player.GameContext) is not { Configuration: { LorenDeepEnabled: true } cfg })
        {
            player.ShowMessage(() => player.GetText("Loren Deep is disabled.", "Sự kiện Loren Deep đang tắt."));
            return default;
        }

        var times = string.Join(", ", cfg.LorenDeepDailyTimes);
        player.ShowMessage(() => player.GetText($"Loren Deep daily times: {times} (Map #{cfg.LorenDeepMapNumber}).", $"Giờ mở Loren Deep hằng ngày: {times} (Bản đồ #{cfg.LorenDeepMapNumber})."));
        return default;
    }
}
