// <copyright file="TrackChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Brings a player to a game master.</summary>
[Guid("7F12326A-9B84-4A56-A013-8C485D7B2EF6")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TrackChatCommandPlugIn_Name), Description = nameof(PlugInResources.TrackChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TraceChatCommandArgs))]
public class TrackChatCommandPlugIn() : MeetPlayerChatCommandPlugInBase(true)
{
    private const string Command = "/track";

    /// <inheritdoc />
    public override string Key => Command;
}
