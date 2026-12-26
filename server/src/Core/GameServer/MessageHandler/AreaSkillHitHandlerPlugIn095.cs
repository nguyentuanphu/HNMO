// <copyright file="AreaSkillHitHandlerPlugIn095.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.AreaSkillHitHandlerPlugIn095_Name), Description = nameof(PlugInResources.AreaSkillHitHandlerPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("71C2E116-D1B2-4F07-9A3B-41CEA1975108")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class AreaSkillHitHandlerPlugIn095 : AreaSkillHitHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => AreaSkillHit095.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => AreaSkillHit095.GetRequiredSize(0);

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        AreaSkillHit095 message = packet;
        if (packet.Length < AreaSkillHit095.GetRequiredSize(message.TargetCount)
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
