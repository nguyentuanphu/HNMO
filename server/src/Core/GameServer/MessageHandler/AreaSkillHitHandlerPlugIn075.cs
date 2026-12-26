// <copyright file="AreaSkillHitHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Hits what an old client names after a skill was used at a place.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AreaSkillHitHandlerPlugIn075_Name), Description = nameof(PlugInResources.AreaSkillHitHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("D08CA02F-C413-4527-B79C-87F3C4641B60")]
public class AreaSkillHitHandlerPlugIn075 : AreaSkillHitHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => AreaSkillHit075.Code;

    /// <inheritdoc />
    protected override int MinimumLength => AreaSkillHit075.GetRequiredSize(0);

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        AreaSkillHit075 message = packet;
        if (packet.Length < AreaSkillHit075.GetRequiredSize(message.TargetCount)
            || player.GetSkillNumber(message.SkillIndex) is not { } number
            || player.SkillList?.GetSkill(number) is not { } skill)
        {
            return;
        }

        for (var i = 0; i < message.TargetCount; i++)
        {
            await this.HitAsync(player, skill, message[i].TargetId, 0).ConfigureAwait(false);
        }
    }
}
