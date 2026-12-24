// <copyright file="GuildChatBridgeNoticePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Tells a player who comes into the world whether the chat of its guild or its alliance can also be read in Discord.</summary>
[Guid("7FE145F7-54D4-4295-A43A-E4A812EF5F29")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildChatBridgeNoticePlugIn_Name), Description = nameof(PlugInResources.GuildChatBridgeNoticePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GuildChatBridgeNoticePlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        var info = await player.GameContext.DiscordSettings.GetInfoAsync(player).ConfigureAwait(false);
        if (info.IsGuildChatBridged)
        {
            player.ShowMessage(() => PlayerMessage.GuildChatMirrored);
        }

        if (info.IsAllianceChatBridged)
        {
            player.ShowMessage(() => PlayerMessage.AllianceChatMirrored);
        }
    }
}
