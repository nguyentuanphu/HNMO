// <copyright file="GoToPlayerChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Brings a game master to a player, like the trace command.</summary>
[Guid("C6083F44-AE46-4DB1-A1BD-6AF03751C403")]
[PlugIn]
[ChatCommandHelp(Command, typeof(TraceChatCommandArgs))]
public class GoToPlayerChatCommandPlugIn() : MeetPlayerChatCommandPlugInBase(false)
{
    private const string Command = "/goto";

    /// <inheritdoc />
    public override string Key => Command;
}
