// <copyright file="WorldChatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Shows a message to the players of all servers.</summary>
[Guid("9529E0ED-9C80-4C00-9328-40D2E147B118")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WorldChatChatCommandPlugIn_Name), Description = nameof(PlugInResources.WorldChatChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command)]
public class WorldChatChatCommandPlugIn : MessageChatCommandPlugInBase
{
    private const string Command = "/world";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override async ValueTask HandleMessageAsync(Player player, string message)
    {
        if (player.GameContext is IGameServerContext { EventPublisher: { } publisher }
            && await ChatPermission.TryPrepareMessageAsync(player, message).ConfigureAwait(false) is { } filtered)
        {
            await publisher.WorldChatMessageAsync(player.Name, filtered).ConfigureAwait(false);
            await player.NotifyChatMessageSentAsync(filtered, ChatMessageType.World).ConfigureAwait(false);
        }
    }
}
