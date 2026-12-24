// <copyright file="DisconnectChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Disconnects a player.</summary>
[Guid("B5E0F108-9E55-48F6-A7A8-220BFAEF2F3E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DisconnectChatCommandPlugIn_Name), Description = nameof(PlugInResources.DisconnectChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DisconnectChatCommandArgs))]
public class DisconnectChatCommandPlugIn : DisconnectChatCommandPlugInBase<DisconnectChatCommandArgs>
{
    private const string Command = "/disconnect";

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
