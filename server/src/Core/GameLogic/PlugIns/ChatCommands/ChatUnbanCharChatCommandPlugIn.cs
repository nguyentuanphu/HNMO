// <copyright file="ChatUnbanCharChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Lets the account of a character chat again.</summary>
[Guid("82E74664-7700-433B-9428-90C17CC71350")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatUnbanCharChatCommandPlugIn_Name), Description = nameof(PlugInResources.ChatUnbanCharChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ChatUnbanCharChatCommandArgs))]
public class ChatUnbanCharChatCommandPlugIn : ChatCommandPlugInBase<ChatUnbanCharChatCommandArgs>
{
    private const string Command = "/chatunban";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, ChatUnbanCharChatCommandArgs arguments)
        => StoredAccounts.ChangeByCharacterNameAsync(player, arguments.CharacterName, x => x.ChatBanUntil = null, target =>
        {
            target?.ShowMessage(() => PlayerMessage.YourChatBanRemovedByGameMaster);
            Show(player, () => PlayerMessage.ChatBanRemoved, this.Key, arguments.CharacterName);
            return default;
        });
}
