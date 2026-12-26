// <copyright file="TalkNpcHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Talks to an NPC.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TalkNpcHandlerPlugIn_Name), Description = nameof(PlugInResources.TalkNpcHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B196FD5E-706D-41A2-BA07-72A3B184151D")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class TalkNpcHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly TalkNpcAction _action = new();

    /// <inheritdoc />
    public override byte Key => TalkToNpcRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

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
