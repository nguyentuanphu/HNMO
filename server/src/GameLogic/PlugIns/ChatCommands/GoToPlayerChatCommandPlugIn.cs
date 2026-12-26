// <copyright file="GoToPlayerChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.PlugIns;

/// <summary>GM command alias (<c>/goto &lt;character&gt;</c>).</summary>
[Guid("C6083F44-AE46-4DB1-A1BD-6AF03751C403")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GoToPlayerChatCommandPlugIn_Name), Description = nameof(PlugInResources.GoToPlayerChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TraceChatCommandArgs), CharacterStatus.GameMaster)]
public sealed class GoToPlayerChatCommandPlugIn : TraceChatCommandPlugIn
{
    private const string Command = "/goto";

    /// <inheritdoc />
    public override string Key => Command;
}
