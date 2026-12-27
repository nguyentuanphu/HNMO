// <copyright file="StartRoyaleChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Handles <c>/startroyale</c> on Arena realms to open Battle Royale sign-ups.</summary>
[Guid("6c2d9a47-1e85-4b3f-9d70-a5e4c1b82f36")]
[PlugIn]
[Display(Name = nameof(PlugInResources.StartRoyaleChatCommandPlugIn_Name), Description = nameof(PlugInResources.StartRoyaleChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(StartDurationChatCommandArgs))]
public class StartRoyaleChatCommandPlugIn : ChatCommandPlugInBase<StartDurationChatCommandArgs>
{
    private const string Command = "/startroyale";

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

        var msg = await player.GameContext.EventRules.HandleEventCommandAsync(player, "startroyale", seconds).ConfigureAwait(false);
        player.ShowMessage(() => msg);
    }
}
