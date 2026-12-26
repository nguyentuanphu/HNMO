// <copyright file="TalkNpcHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Talks to an NPC with an old client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TalkNpcHandlerPlugIn075_Name), Description = nameof(PlugInResources.TalkNpcHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("61732821-5881-41C1-931D-88CFE2A075FE")]
[MaximumClient(0, 99, ClientLanguage.Invariant)]
public class TalkNpcHandlerPlugIn075 : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly TalkNpcAction075 _action = new();

    /// <inheritdoc />
    public override byte Key => TalkToNpcRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => TalkToNpcRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (player.CurrentMap?.GetObject(((TalkToNpcRequest)packet).NpcId) is NonPlayerCharacter npc)
        {
            await this._action.TalkToNpcAsync(player, npc).ConfigureAwait(false);
        }
    }
}
