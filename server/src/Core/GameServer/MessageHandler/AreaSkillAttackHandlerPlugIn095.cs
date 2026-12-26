// <copyright file="AreaSkillAttackHandlerPlugIn095.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn095_Name), Description = nameof(PlugInResources.AreaSkillAttackHandlerPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("2C293304-713C-4D43-9C24-6A308DD9686C")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class AreaSkillAttackHandlerPlugIn095 : AreaSkillAttackHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => AreaSkill095.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => AreaSkill095.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        AreaSkill095 message = packet;
        return this.AttackAsync(player, message.SkillIndex, new(message.TargetX, message.TargetY), message.Rotation);
    }
}
