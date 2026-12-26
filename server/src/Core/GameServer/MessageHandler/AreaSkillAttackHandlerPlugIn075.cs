// <copyright file="AreaSkillAttackHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses a skill at a place, with an old client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn075_Name), Description = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("A03821B8-2A8E-4A1D-A45D-C92C7621DC8A")]
public class AreaSkillAttackHandlerPlugIn075 : AreaSkillAttackHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => AreaSkill075.Code;

    /// <inheritdoc />
    protected override int MinimumLength => AreaSkill075.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        AreaSkill075 message = packet;
        return this.AttackAsync(player, message.SkillIndex, new(message.TargetX, message.TargetY), message.Rotation);
    }
}
