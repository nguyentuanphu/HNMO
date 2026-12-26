// <copyright file="ChatCommandListRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles the request for the commands which the player can use.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatCommandListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.ChatCommandListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B1E3C0F5-5D6A-4E52-9A73-8C0F1D2B4A66")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ChatCommandListRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public byte Key => 0x00;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (player is Player { SelectedCharacter: not null } asking)
        {
            var commands = asking.GetAvailableChatCommandInfos();
            await asking.InvokeViewPlugInAsync<IChatCommandListViewPlugIn>(x => x.ShowChatCommandListAsync(commands)).ConfigureAwait(false);
        }
    }
}
