// <copyright file="TraceChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Brings a game master to a player.</summary>
[Guid("F22C989B-A2A1-4991-B6C2-658337CC19CE")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TraceChatCommandPlugIn_Name), Description = nameof(PlugInResources.TraceChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TraceChatCommandArgs))]
public class TraceChatCommandPlugIn() : MeetPlayerChatCommandPlugInBase(false)
{
    private const string Command = "/trace";

    /// <inheritdoc />
    public override string Key => Command;
}
