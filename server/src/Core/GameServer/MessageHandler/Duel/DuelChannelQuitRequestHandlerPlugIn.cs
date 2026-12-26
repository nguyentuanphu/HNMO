// <copyright file="DuelChannelQuitRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Stops watching a duel.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelChannelQuitRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DuelChannelQuitRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("47E7FBBD-F5FE-41D1-8086-934D4DE86828")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
[BelongsToGroup(DuelGroupHandlerPlugIn.GroupKey)]
public class DuelChannelQuitRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly DuelActions _action = new();

    /// <inheritdoc />
    public override byte Key => DuelChannelQuitRequest.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.HandleDuelChannelQuitRequestAsync(player);
}
