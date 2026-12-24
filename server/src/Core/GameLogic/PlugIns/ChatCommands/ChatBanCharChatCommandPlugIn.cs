// <copyright file="ChatBanCharChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Bans the account of a character from chatting.</summary>
[Guid("287AE9A6-E434-4E52-A791-8AAD267A8E05")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatBanCharChatCommandPlugIn_Name), Description = nameof(PlugInResources.ChatBanCharChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ChatBanCharChatCommandArgs))]
public class ChatBanCharChatCommandPlugIn : ChatBanChatCommandPlugInBase
{
    private const string Command = "/chatban";

    /// <inheritdoc />
    public override string Key => Command;
}
