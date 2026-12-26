// <copyright file="TargetedSkillHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses a skill on something with an old client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TargetedSkillHandlerPlugIn075_Name), Description = nameof(PlugInResources.TargetedSkillHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("83D2ABC0-6491-409A-8525-941794C54660")]
public class TargetedSkillHandlerPlugIn075 : TargetedSkillHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => TargetedSkill075.Code;

    /// <inheritdoc />
    protected override int MinimumLength => TargetedSkill075.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        TargetedSkill075 message = packet;
        return this.UseAsync(player, player.GetSkillNumber(message.SkillIndex), message.TargetId);
    }
}
