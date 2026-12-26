// <copyright file="RageSkillAttackHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Shows an attack of a rage fighter to everybody around.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RageSkillAttackHandlerPlugIn_Name), Description = nameof(PlugInResources.RageSkillAttackHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D09ED5FB-DB6F-4707-A740-144CF2BA5D92")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class RageSkillAttackHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => RageAttackRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => RageAttackRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        RageAttackRequest message = packet;
        var number = message.SkillId;
        if (player.SkillList?.GetSkill(number)?.Skill is { } skill
            && player.CurrentMap?.GetObject(message.TargetId) is IAttackable target
            && RageSkillAttackAction.IsTargetInReach(player.Position, target.Position, skill.Range))
        {
            await player.ForEachWorldObserverAsync<IShowRageAttackPlugIn>(x => x.ShowAttackAsync(player, target, number), true).ConfigureAwait(false);
        }
    }
}
