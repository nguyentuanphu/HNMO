// <copyright file="TraceChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Brings a game master to a player.</summary>
[Guid("F22C989B-A2A1-4991-B6C2-658337CC19CE")]
[PlugIn]
[ChatCommandHelp(Command, typeof(TraceChatCommandArgs))]
public class TraceChatCommandPlugIn() : MeetPlayerChatCommandPlugInBase(false)
{
    private const string Command = "/trace";

    /// <inheritdoc />
    public override string Key => Command;
}
