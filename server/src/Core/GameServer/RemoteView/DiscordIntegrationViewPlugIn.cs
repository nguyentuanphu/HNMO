// <copyright file="DiscordIntegrationViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using DiscordIntegrationInfo = HNMO.GameLogic.Views.DiscordIntegrationInfo;

/// <summary>Sends what has to do with Discord. Only a client which has asked for it once knows the packet for messages.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DiscordIntegrationViewPlugIn_Name), Description = nameof(PlugInResources.DiscordIntegrationViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D1CFC066-B31F-4FE9-8435-4AE4AEB92B5A")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class DiscordIntegrationViewPlugIn(RemotePlayer player) : IDiscordIntegrationViewPlugIn
{
    private volatile bool _isSupportedByClient;

    /// <inheritdoc />
    public ValueTask ShowDiscordIntegrationInfoAsync(DiscordIntegrationInfo info)
    {
        this._isSupportedByClient = true;
        return player.Connection.SendDiscordIntegrationInfoAsync(
            info.IsAccountLinked,
            info.IsGuildChatBridged,
            info.IsAllianceChatBridged,
            info.IsWorldChatBridged,
            info.RichPresenceApplicationId.Fit(20),
            info.RichPresenceLargeImageKey.Fit(32),
            info.RichPresenceSmallImageKey.Fit(32),
            info.InviteUrl.Fit(100),
            info.LinkedUserName.Fit(32));
    }

    /// <inheritdoc />
    public ValueTask ShowLinkCodeAsync(LinkCodeResult result, string code, TimeSpan lifetime)
        => player.Connection.SendDiscordLinkCodeAsync((DiscordLinkCode.DiscordLinkCodeResult)result, code.Fit(10), result == LinkCodeResult.Success ? (byte)lifetime.TotalMinutes : (byte)0);

    /// <inheritdoc />
    public async ValueTask<bool> TryShowExternalChatMessageAsync(ExternalChatScope scope, string senderName, string message)
    {
        if (!this._isSupportedByClient)
        {
            return false;
        }

        await player.Connection.SendExternalChatMessageAsync(ExternalChatMessage.ExternalChatSource.Discord, (ExternalChatMessage.ExternalChatScope)scope, senderName.Fit(48), message).ConfigureAwait(false);
        return true;
    }
}
