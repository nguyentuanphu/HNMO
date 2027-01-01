// <copyright file="ChatCommandListRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handler for the request of the list of available chat commands.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatCommandListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.ChatCommandListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B1E3C0F5-5D6A-4E52-9A73-8C0F1D2B4A66")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class ChatCommandListRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>The answer has about 19 KB; a client asks for it when a window opens.</summary>
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 10, perSecond: 1);

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => ChatCommandListRequest.SubCode;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || !RateLimiter.TryTake(player))
        {
            return;
        }

        var commands = player.GetAvailableChatCommandInfos().ToList();
        await player.InvokeViewPlugInAsync<IChatCommandListViewPlugIn>(p => p.ShowChatCommandListAsync(commands)).ConfigureAwait(false);
    }
}
