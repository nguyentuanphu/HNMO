// <copyright file="StartGuildWarChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/startguildwar</c> on Arena realms to open Arena Guild War sign-ups.</summary>
[Guid("9b4e7f12-3c68-4d2a-a51e-7d0f8c3b6e49")]
[PlugIn]
[Display(Name = nameof(PlugInResources.StartGuildWarChatCommandPlugIn_Name), Description = nameof(PlugInResources.StartGuildWarChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(StartDurationChatCommandArgs))]
public class StartGuildWarChatCommandPlugIn : ChatCommandPlugInBase<StartDurationChatCommandArgs>
{
    private const string Command = "/startguildwar";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, StartDurationChatCommandArgs arguments)
    {
        if (player.GameContext.Realm != RealmKind.Arena)
        {
            player.ShowMessage(() => player.GetText("This command is only available in the Arena realm.", "Lệnh này chỉ dùng được ở máy chủ Đấu trường."));
            return;
        }

        var seconds = arguments.Seconds ?? 120;
        if (seconds < 10 || seconds > 3600)
        {
            player.ShowMessage(() => player.GetText("Sign-up duration must be between 10 and 3600 seconds.", "Thời gian đăng ký phải từ 10 đến 3600 giây."));
            return;
        }

        var msg = await player.GameContext.EventRules.HandleEventCommandAsync(player, "startguildwar", seconds).ConfigureAwait(false);
        player.ShowMessage(() => msg);
    }
}
