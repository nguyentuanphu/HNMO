// <copyright file="RageSkillAttackRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Looks for the targets of a rage fighter.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RageSkillAttackRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.RageSkillAttackRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A88920A7-BADA-40C0-ADF1-C1ACFE4345B3")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class RageSkillAttackRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly RageSkillAttackAction _action = new();

    /// <inheritdoc />
    public override byte Key => RageAttackRangeRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => RageAttackRangeRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        RageAttackRangeRequest message = packet;
        return this._action.AttackAsync(player, message.TargetId, message.SkillId);
    }
}
