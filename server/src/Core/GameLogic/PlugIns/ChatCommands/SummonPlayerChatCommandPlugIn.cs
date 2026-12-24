// <copyright file="SummonPlayerChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Brings a player to a game master, like the track command.</summary>
[Guid("D7194055-BF57-4EC2-B2CE-7B014862D504")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SummonPlayerChatCommandPlugIn_Name), Description = nameof(PlugInResources.SummonPlayerChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TraceChatCommandArgs))]
public class SummonPlayerChatCommandPlugIn() : MeetPlayerChatCommandPlugInBase(true)
{
    private const string Command = "/summon";

    /// <inheritdoc />
    public override string Key => Command;
}
