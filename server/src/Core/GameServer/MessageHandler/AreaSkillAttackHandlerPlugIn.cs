// <copyright file="AreaSkillAttackHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses a skill at a place.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn_Name), Description = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9681BED4-70E8-4017-B27C-5EEE164DD7B0")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class AreaSkillAttackHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly AreaSkillAttackAction _action = new();

    /// <inheritdoc />
    public override byte Key => AreaSkill.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => AreaSkill.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        AreaSkill message = packet;
        if (player.SkillList?.GetSkill(message.SkillId)?.Skill is not { } skill
            || (skill.SkillType == SkillType.AreaSkillExplicitHits && !player.SkillHitValidator.TryRegisterAnimation(message.SkillId, message.AnimationCounter)))
        {
            return;
        }

        await this._action.AttackAsync(player, message.ExtraTargetId, message.SkillId, new(message.TargetX, message.TargetY), message.Rotation).ConfigureAwait(false);
    }
}
