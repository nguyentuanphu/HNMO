// <copyright file="LmsChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Handles <c>/lms</c> for Last Man Standing status and entry.</summary>
[Guid("2D1B8F33-5A6C-4C12-901F-6B7D8E9A0123")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LmsChatCommandPlugIn_Name), Description = nameof(PlugInResources.LmsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class LmsChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/lms";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (S6EventsPlugIn.Find(player.GameContext) is not { Configuration: { LmsEnabled: true } cfg })
        {
            player.ShowMessage(() => player.GetText("Last Man Standing is disabled.", "Sự kiện Sinh Tồn đang tắt."));
            return default;
        }

        var times = string.Join(", ", cfg.LmsDailyTimes);
        player.ShowMessage(() => player.GetText($"Last Man Standing daily times: {times}.", $"Giờ mở Sinh Tồn hằng ngày: {times}."));
        return default;
    }
}
