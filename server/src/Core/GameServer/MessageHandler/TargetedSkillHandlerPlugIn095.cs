// <copyright file="TargetedSkillHandlerPlugIn095.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.TargetedSkillHandlerPlugIn095_Name), Description = nameof(PlugInResources.TargetedSkillHandlerPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("B879F514-D8CF-4ADB-BC43-405B806A856A")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class TargetedSkillHandlerPlugIn095 : TargetedSkillHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => TargetedSkill095.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => TargetedSkill095.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        TargetedSkill095 message = packet;
        return this.UseAsync(player, player.GetSkillNumber(message.SkillIndex), message.TargetId);
    }
}
