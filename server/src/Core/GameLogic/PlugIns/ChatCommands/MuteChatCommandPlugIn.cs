// <copyright file="MuteChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Bans the account of a character from chatting, like the chatban command.</summary>
[Guid("A4E61D22-8C24-4B9E-8F9B-48DF1539A201")]
[PlugIn]
[ChatCommandHelp(Command, typeof(ChatBanCharChatCommandArgs))]
public class MuteChatCommandPlugIn : ChatBanChatCommandPlugInBase
{
    private const string Command = "/mute";

    /// <inheritdoc />
    public override string Key => Command;
}
