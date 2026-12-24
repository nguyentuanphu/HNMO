// <copyright file="GuildDisconnectChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Disconnects all members of a guild.</summary>
[Guid("F23262E6-0D7C-4B9C-8CD5-7E44AF4EE469")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildDisconnectChatCommandPlugIn_Name), Description = nameof(PlugInResources.GuildDisconnectChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(GuildDisconnectChatCommandArgs))]
public class GuildDisconnectChatCommandPlugIn : DisconnectChatCommandPlugInBase<GuildDisconnectChatCommandArgs>
{
    private const string Command = "/guilddisconnect";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, GuildDisconnectChatCommandArgs arguments)
    {
        foreach (var member in await GuildMembers.FindAsync(player, arguments.GuildName).ConfigureAwait(false))
        {
            this.Disconnect(player, member, () => PlayerMessage.GuildDisconnectResult);
        }
    }
}
