// <copyright file="DuelStopResponseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Ends a duel.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelStopResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.DuelStopResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("98787A41-4729-4DC8-A00F-B06CC7207598")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
[BelongsToGroup(DuelGroupHandlerPlugIn.GroupKey)]
public class DuelStopResponseHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly DuelActions _action = new();

    /// <inheritdoc />
    public override byte Key => DuelStopRequest.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.HandleStopDuelRequestAsync(player);
}
