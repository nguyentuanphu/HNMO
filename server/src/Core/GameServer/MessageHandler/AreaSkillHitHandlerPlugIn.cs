// <copyright file="AreaSkillHitHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Hits what the client names after a skill was used at a place.</summary>
/// <remarks>
/// Missing: how the counter of the hits is checked. Unconfirmed: a skill without a number is the last one, and then the number of its use doesn't matter.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AreaSkillHitHandlerPlugIn_Name), Description = nameof(PlugInResources.AreaSkillHitHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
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

        var validator = player.SkillHitValidator;
        if (definition.SkillType != SkillType.AreaSkillExplicitHits)
        {
            for (var i = 0; i < message.TargetCount; i++)
            {
                await this.HitAsync(player, skill, message[i].TargetId, 0).ConfigureAwait(false);
            }
        }
        else if (message.TargetCount > 0 && validator.IsHitCounterValid(number, message[0].AnimationCounter, message.HitCounter))
        {
            var isCounted = false;
            try
            {
                for (var i = 0; i < message.TargetCount; i++)
                {
                    var state = validator.IsHitValid(number, message[i].AnimationCounter);
                    isCounted |= state != SkillHitState.Unknown;
                    if (state != SkillHitState.Valid)
                    {
                        break;
                    }

                    await this.HitAsync(player, skill, message[i].TargetId, message[i].AnimationCounter).ConfigureAwait(false);
                }
            }
            finally
            {
                if (isCounted)
                {
                    validator.IncreaseCounterAfterHit();
                }
            }
        }
    }
}
