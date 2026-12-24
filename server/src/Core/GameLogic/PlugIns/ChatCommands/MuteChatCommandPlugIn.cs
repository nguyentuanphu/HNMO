// <copyright file="MuteChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Bans the account of a character from chatting, like the chatban command.</summary>
[Guid("A4E61D22-8C24-4B9E-8F9B-48DF1539A201")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MuteChatCommandPlugIn_Name), Description = nameof(PlugInResources.MuteChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ChatBanCharChatCommandArgs))]
public class MuteChatCommandPlugIn : ChatBanChatCommandPlugInBase
{
    private const string Command = "/mute";

    /// <inheritdoc />
    public override string Key => Command;
}
