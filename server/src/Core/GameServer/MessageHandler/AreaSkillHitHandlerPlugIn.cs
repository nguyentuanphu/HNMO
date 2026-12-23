// <copyright file="AreaSkillHitHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Hits what the client names after a skill was used at a place.</summary>
/// <remarks>
/// Missing: how the counter of the hits is checked. Unconfirmed: a skill without a number is the last one, and then the number of its use doesn't matter.
/// </remarks>
[PlugIn]
[Guid("2F5848FD-A1BD-488B-84B3-FD88BDEF5AC8")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class AreaSkillHitHandlerPlugIn : AreaSkillHitHandlerPlugInBase, IPacketHandlerPlugIn
{
    private const int NeededLength = 11;

    /// <inheritdoc />
    public override byte Key => AreaSkillHit.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        AreaSkillHit message = packet;
        var number = message.SkillId == 0 ? player.SkillHitValidator.LastRegisteredSkillId : message.SkillId;
        if (packet.Length < AreaSkillHit.GetRequiredSize(message.TargetCount) || player.SkillList?.GetSkill(number) is not { Skill: { } definition } skill)
        {
            return;
        }

        // Only the use of such a skill has a number.
        var isNumbered = message.SkillId != 0 && definition.SkillType == SkillType.AreaSkillExplicitHits;
        for (var i = 0; i < message.TargetCount; i++)
        {
            await this.HitAsync(player, skill, message[i].TargetId, isNumbered ? message[i].AnimationCounter : (byte)0).ConfigureAwait(false);
        }
    }
}
