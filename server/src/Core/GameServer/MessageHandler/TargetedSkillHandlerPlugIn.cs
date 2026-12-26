// <copyright file="TargetedSkillHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses a skill on something.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TargetedSkillHandlerPlugIn_Name), Description = nameof(PlugInResources.TargetedSkillHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B07D03C-509C-4AEC-972C-A99DB77561F2")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
public class TargetedSkillHandlerPlugIn : TargetedSkillHandlerPlugInBase, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => TargetedSkill.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => TargetedSkill.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        TargetedSkill message = packet;
        return this.UseAsync(player, message.SkillId, message.TargetId);
    }
}
