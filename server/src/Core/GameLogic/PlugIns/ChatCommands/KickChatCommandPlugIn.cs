// <copyright file="KickChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Disconnects a player, like the disconnect command.</summary>
[Guid("B5F72E33-9D35-4CA0-90AC-59EF2640B302")]
[PlugIn]
[Display(Name = nameof(PlugInResources.KickChatCommandPlugIn_Name), Description = nameof(PlugInResources.KickChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DisconnectChatCommandArgs))]
public class KickChatCommandPlugIn : DisconnectChatCommandPlugInBase<DisconnectChatCommandArgs>
{
    private const string Command = "/kick";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, DisconnectChatCommandArgs arguments)
    {
        if (await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is { } target)
        {
            this.Disconnect(player, target, () => PlayerMessage.CommandResultPlayerDisconnected);
        }
    }
}
